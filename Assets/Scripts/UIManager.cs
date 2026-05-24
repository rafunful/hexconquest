using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using System.Collections.Generic;

/// <summary>
/// Builds and drives the entire UI at runtime.
///
/// Panels use point-anchors throughout so anchoredPosition always means
/// "offset from the anchor corner" and sizeDelta is always the real pixel size.
///
/// Anchor/pivot shorthand:
///   TL = top-left (0,1)   TR = top-right (1,1)   TC = top-centre (0.5,1)
///   ML = mid-left (0,0.5)  MR = mid-right (1,0.5)
///   BL = bot-left (0,0)    BC = bot-centre (0.5,0)
/// </summary>
[DefaultExecutionOrder(-30)]
public class UIManager : MonoBehaviour
{
    private Canvas _canvas;
    private Font   _font;

    // ── Name popup ────────────────────────────────────────────────────────────
    private GameObject _namePopup;
    private InputField _nameInput;

    // ── Resource window ───────────────────────────────────────────────────────
    private Text _foodTxt, _woodTxt, _stoneTxt;

    // ── Territory popup ───────────────────────────────────────────────────────
    private GameObject     _terrPopup;
    private Text           _terrInfo;
    private Button         _harvestBtn;   // kept for legacy refresh path (individual tile)
    private Button         _moveBtn;
    private Button         _occupyBtn;
    private HexTile        _popupTile;
    private TerritoryGroup _popupGroup;
    private List<GameObject> _dynamicBtnGOs = new List<GameObject>();

    // ── Castle popup ──────────────────────────────────────────────────────────
    private GameObject _castlePopup;
    private Text       _ownerTxt;
    private GameObject _buildSection;
    // Wall card sub-elements
    private Button _wallBuildBtn;
    private Text   _wallCountdownTxt;
    private Text   _wallBuiltTxt;
    private GameManager.WallState _lastWallState = GameManager.WallState.NotBuilt;

    // ── Army HUD (bottom centre) ──────────────────────────────────────────────
    private Button[] _armyBtns = new Button[2];

    private static readonly Color[] ArmyActiveColors =
    {
        new Color(0.20f, 0.50f, 0.90f),   // Army 0 active  (blue)
        new Color(0.90f, 0.50f, 0.10f),   // Army 1 active  (orange)
    };
    private static readonly Color[] ArmyDimColors =
    {
        new Color(0.10f, 0.26f, 0.48f),   // Army 0 dimmed
        new Color(0.48f, 0.26f, 0.05f),   // Army 1 dimmed
    };

    // ── Lifecycle ─────────────────────────────────────────────────────────────

    void Awake()
    {
        EnsureEventSystem();
        _font = GetFont();
        BuildCanvas();
        BuildNamePopup();
        BuildResourceWindow();
        BuildTerritoryPopup();
        BuildCastlePopup();
        BuildArmyHUD();

        _terrPopup   .SetActive(false);
        _castlePopup .SetActive(false);
        _buildSection.SetActive(false);
    }

    void Start()
    {
        var gm = GameManager.Instance;
        gm.OnTileSelected      += OnTileSelected;
        gm.OnSelectionCleared  += OnSelectionCleared;
        gm.OnResourcesChanged  += OnResourcesChanged;
        gm.OnWallStateChanged  += OnWallStateChanged;
        gm.OnTerritoryOccupied += _ => RepopulateCurrentPopup();
        gm.OnArmySelected      += RefreshArmyHUD;

        _namePopup.SetActive(true);
        UpdateResourceDisplay(0, 0, 0);
        RefreshArmyHUD(0);  // Army 0 is selected at start
    }

    void OnDestroy()
    {
        var gm = GameManager.Instance;
        if (gm == null) return;
        gm.OnTileSelected      -= OnTileSelected;
        gm.OnSelectionCleared  -= OnSelectionCleared;
        gm.OnResourcesChanged  -= OnResourcesChanged;
        gm.OnWallStateChanged  -= OnWallStateChanged;
        gm.OnArmySelected      -= RefreshArmyHUD;
    }

    // ── Event handlers ────────────────────────────────────────────────────────

    void OnTileSelected(HexTile tile)
    {
        if (tile.HasCastle)
        {
            _terrPopup.SetActive(false);
            ClearDynamicButtons();
            PopulateCastle();
            _castlePopup.SetActive(true);
        }
        else
        {
            _castlePopup.SetActive(false);
            _popupTile  = tile;
            _popupGroup = GameManager.Instance.SelectedGroup;

            if (_popupGroup != null)
            {
                _terrPopup.SetActive(false);
                ClearDynamicButtons();
                if (_popupGroup.IsOwned)
                {
                    LaunchInspector(_popupGroup);
                }
                else
                {
                    PopulateGroup(_popupGroup);
                    _terrPopup.SetActive(true);
                }
            }
            else
            {
                PopulateTerritory(tile);
                _terrPopup.SetActive(true);
            }
        }
    }

    void LaunchInspector(TerritoryGroup group)
    {
        if (!GameManager.Instance.GameplayEnabled) return;
        if (TerritoryInspector.Instance != null) return;   // already open

        var go = new GameObject("TerritoryInspector");
        DontDestroyOnLoad(go);
        go.AddComponent<TerritoryInspector>().Begin(group, () =>
        {
            GameManager.Instance.ClearSelection();
        });
    }

    void OnSelectionCleared()
    {
        ClearDynamicButtons();
        _terrPopup  .SetActive(false);
        _castlePopup.SetActive(false);
        _popupGroup = null;
        _popupTile  = null;
    }

    void OnResourcesChanged(int f, int w, int s)
    {
        UpdateResourceDisplay(f, w, s);
        RefreshWallBuildButton();
    }

    void OnWallStateChanged(GameManager.WallState state, int countdown)
    {
        _lastWallState = state;
        bool isNot   = state == GameManager.WallState.NotBuilt;
        bool isConst = state == GameManager.WallState.UnderConstruction;
        bool isBuilt = state == GameManager.WallState.Built;

        _wallBuildBtn    .gameObject.SetActive(isNot);
        _wallCountdownTxt.gameObject.SetActive(isConst);
        _wallBuiltTxt    .gameObject.SetActive(isBuilt);

        if (isNot)   RefreshWallBuildButton();
        if (isConst) _wallCountdownTxt.text = countdown.ToString();
    }

    // ── Data population ───────────────────────────────────────────────────────

    // ── Territory / Group popup population ────────────────────────────────────

    /// <summary>
    /// Routes to neutral-camp or owned-group display depending on territory state.
    /// </summary>
    void PopulateGroup(TerritoryGroup group)
    {
        ClearDynamicButtons();

        bool hasLivingGarrison = group.Garrison.Exists(u => u.IsAlive);
        if (!group.IsOwned && hasLivingGarrison)
            PopulateNeutralCamp(group);
        else
            PopulateOwnedGroup(group);
    }

    // ── Neutral camp (unowned + has garrison) ─────────────────────────────────

    void PopulateNeutralCamp(TerritoryGroup group)
    {
        int sw = 0, ar = 0;
        foreach (var u in group.Garrison)
        {
            if (!u.IsAlive) continue;
            if (u.Type == UnitData.UnitType.Swordsman) sw++; else ar++;
        }
        _terrInfo.text = $"Swordsmen: {sw}  |  Archers: {ar}";

        bool adjacent = GameManager.Instance.IsGroupAdjacentToOwnedTerritory(group);
        float btnH   = 44f;
        float btnGap = 7f;
        int   btnCount = 1 + (adjacent ? 1 : 0);  // View Details always; Attack! only if adjacent
        float panelH = 130f + btnCount * (btnH + btnGap) + 18f;
        var   rt     = _terrPopup.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(275f, panelH);

        var capturedGroup = group;
        float yOff = -136f;

        if (adjacent)
        {
            var atkBtn = NewBtn(_terrPopup, "Attack!", 20,
                V2(0.5f, 1f), V2(0.5f, 1f), V2(0.5f, 1f),
                V2(0f, yOff), V2(225f, btnH), new Color(0.52f, 0.08f, 0.08f));
            atkBtn.onClick.AddListener(() =>
            {
                var gm   = GameManager.Instance;
                var army = gm.ActiveArmy;
                if (!gm.ArmyBusy && army != null && army.IsAlive)
                    gm.BattleTerritory(capturedGroup);
            });
            _dynamicBtnGOs.Add(atkBtn.gameObject);
            yOff -= (btnH + btnGap);
        }

        var detailsBtn = NewBtn(_terrPopup, "View Details", 20,
            V2(0.5f, 1f), V2(0.5f, 1f), V2(0.5f, 1f),
            V2(0f, yOff), V2(225f, btnH), new Color(0.12f, 0.22f, 0.42f));
        detailsBtn.onClick.AddListener(() =>
        {
            _terrPopup.SetActive(false);
            ClearDynamicButtons();
            LaunchInspector(capturedGroup);
        });
        _dynamicBtnGOs.Add(detailsBtn.gameObject);
    }

    // ── Owned group (resources + Move Army) ───────────────────────────────────

    /// <summary>
    /// Builds a dynamic list of per-resource-tile harvest buttons for the group,
    /// plus a "Move Army" button.  Multiple tiles of the same resource type are
    /// numbered (e.g. "Get Wood 1", "Get Wood 2") so the player can target each
    /// specific source independently.
    /// </summary>
    void PopulateOwnedGroup(TerritoryGroup group)
    {
        // ── Collect resource tiles ────────────────────────────────────────────
        var resTiles = new List<HexTile>();
        foreach (var m in group.Members)
            if (m.Resource != ResourceType.Empty)
                resTiles.Add(m);

        // Count how many of each type so we know whether to add a number suffix
        var typeCounts = new Dictionary<ResourceType, int>();
        foreach (var t in resTiles)
        {
            if (!typeCounts.ContainsKey(t.Resource)) typeCounts[t.Resource] = 0;
            typeCounts[t.Resource]++;
        }

        // Build info label
        if (resTiles.Count == 0)
            _terrInfo.text = "No resources";
        else
            _terrInfo.text = $"{resTiles.Count} resource{(resTiles.Count > 1 ? "s" : "")} available";

        // ── Resize panel ──────────────────────────────────────────────────────
        int   btnTotal  = resTiles.Count + 1;
        float btnH      = 44f;
        float btnGap    = 7f;
        float panelH    = 130f + btnTotal * (btnH + btnGap) + 18f;
        var   rt        = _terrPopup.GetComponent<RectTransform>();
        rt.sizeDelta    = new Vector2(275f, panelH);

        // ── Harvest buttons ───────────────────────────────────────────────────
        var instanceIdx = new Dictionary<ResourceType, int>();
        float yOff = -136f;

        foreach (var resTile in resTiles)
        {
            if (!instanceIdx.ContainsKey(resTile.Resource)) instanceIdx[resTile.Resource] = 0;
            instanceIdx[resTile.Resource]++;

            bool   multi   = typeCounts[resTile.Resource] > 1;
            int    num     = instanceIdx[resTile.Resource];
            string resName = ResourceName(resTile.Resource);
            string label   = multi ? $"Get {resName} {num}" : $"Get {resName}";
            Color  btnCol  = ResourceBtnColor(resTile.Resource);

            var captured = resTile;
            var btn = NewBtn(_terrPopup, label, 18,
                V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f),
                V2(0f, yOff), V2(225f, btnH), btnCol);
            btn.onClick.AddListener(() =>
            {
                if (!GameManager.Instance.ArmyBusy)
                    GameManager.Instance.HarvestResource(captured);
            });
            _dynamicBtnGOs.Add(btn.gameObject);
            yOff -= (btnH + btnGap);
        }

        // ── Move Army button ──────────────────────────────────────────────────
        var repTile = group.GetRepresentativeTile();
        var moveBtn = NewBtn(_terrPopup, "Move Army", 19,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f),
            V2(0f, yOff), V2(225f, btnH), new Color(0.18f, 0.22f, 0.38f));
        moveBtn.onClick.AddListener(() =>
        {
            if (repTile != null && !GameManager.Instance.ArmyBusy)
                GameManager.Instance.MoveArmy(repTile);
        });
        _dynamicBtnGOs.Add(moveBtn.gameObject);
    }

    /// <summary>
    /// Fallback for ungrouped individual tiles.
    /// </summary>
    void PopulateTerritory(HexTile tile)
    {
        ClearDynamicButtons();

        bool isLand = tile.Type == TerritoryType.Land;

        if      (tile.Resource == ResourceType.Wheat) _terrInfo.text = $"Food:  {tile.ResourceValue}";
        else if (tile.Resource == ResourceType.Tree)  _terrInfo.text = $"Wood:  {tile.ResourceValue}";
        else if (tile.Resource == ResourceType.Rock)  _terrInfo.text = $"Stone: {tile.ResourceValue}";
        else if (tile.Type == TerritoryType.Ocean)    _terrInfo.text = "Ocean (impassable)";
        else if (tile.Type == TerritoryType.Lake)     _terrInfo.text = "Lake (impassable)";
        else                                          _terrInfo.text = "Empty";

        // Compute panel height based on visible buttons
        int   btnCount = 0;
        if (isLand) btnCount++;                                        // Move Army
        if (isLand && tile.Resource != ResourceType.Empty) btnCount++; // Harvest
        if (isLand && !tile.IsOwned) btnCount++;                       // Occupy

        float btnH   = 44f;
        float btnGap = 7f;
        float panelH = 130f + btnCount * (btnH + btnGap) + 18f;
        var   rt     = _terrPopup.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(275f, Mathf.Max(160f, panelH));

        float yOff = -136f;

        if (isLand)
        {
            _moveBtn = NewBtn(_terrPopup, "Move Army", 19,
                V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f),
                V2(0f, yOff), V2(225f, btnH), new Color(0.18f,0.22f,0.38f));
            var t_ = tile;
            _moveBtn.onClick.AddListener(() =>
            {
                if (!GameManager.Instance.ArmyBusy) GameManager.Instance.MoveArmy(t_);
            });
            _dynamicBtnGOs.Add(_moveBtn.gameObject);
            yOff -= (btnH + btnGap);
        }

        if (isLand && tile.Resource != ResourceType.Empty)
        {
            _harvestBtn = NewBtn(_terrPopup, $"Harvest {ResourceName(tile.Resource)}", 19,
                V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f),
                V2(0f, yOff), V2(225f, btnH), ResourceBtnColor(tile.Resource));
            var t_ = tile;
            _harvestBtn.onClick.AddListener(() =>
            {
                if (!GameManager.Instance.ArmyBusy) GameManager.Instance.HarvestResource(t_);
            });
            _dynamicBtnGOs.Add(_harvestBtn.gameObject);
            yOff -= (btnH + btnGap);
        }

        if (isLand && !tile.IsOwned)
        {
            _occupyBtn = NewBtn(_terrPopup, "Occupy Territory", 19,
                V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f),
                V2(0f, yOff), V2(225f, btnH), new Color(0.38f,0.18f,0.18f));
            var t_ = tile;
            _occupyBtn.onClick.AddListener(() =>
            {
                if (!GameManager.Instance.ArmyBusy) GameManager.Instance.OccupyTerritory(t_);
            });
            _dynamicBtnGOs.Add(_occupyBtn.gameObject);
        }
    }

    void RepopulateCurrentPopup()
    {
        if (_popupGroup != null)   PopulateGroup(_popupGroup);
        else if (_popupTile != null) PopulateTerritory(_popupTile);
    }

    void ClearDynamicButtons()
    {
        foreach (var go in _dynamicBtnGOs) if (go != null) Destroy(go);
        _dynamicBtnGOs.Clear();
        _moveBtn = null; _harvestBtn = null; _occupyBtn = null;
    }

    static string ResourceName(ResourceType r) =>
        r == ResourceType.Wheat ? "Food" :
        r == ResourceType.Tree  ? "Wood" : "Stone";

    static Color ResourceBtnColor(ResourceType r) =>
        r == ResourceType.Wheat ? new Color(0.36f, 0.30f, 0.08f) :
        r == ResourceType.Tree  ? new Color(0.14f, 0.32f, 0.10f) :
                                  new Color(0.28f, 0.28f, 0.34f);

    void PopulateCastle()
    {
        _ownerTxt.text = $"Owner: {GameManager.Instance.PlayerName}";
        _buildSection.SetActive(false);
        RefreshWallBuildButton();
    }

    void RefreshWallBuildButton()
    {
        if (_wallBuildBtn == null) return;
        if (_lastWallState != GameManager.WallState.NotBuilt) return;

        bool can = GameManager.Instance.CanBuildWall();
        _wallBuildBtn.interactable = can;
        var cb = _wallBuildBtn.colors;
        cb.normalColor = can ? new Color(0.18f, 0.28f, 0.18f) : new Color(0.18f, 0.18f, 0.18f);
        _wallBuildBtn.colors = cb;
    }

    void UpdateResourceDisplay(int f, int w, int s)
    {
        _foodTxt .text = $"Food:  {f}";
        _woodTxt .text = $"Wood:  {w}";
        _stoneTxt.text = $"Stone: {s}";
    }

    void RefreshArmyHUD(int activeIdx)
    {
        for (int i = 0; i < 2; i++)
        {
            if (_armyBtns[i] == null) continue;
            Color c = (i == activeIdx) ? ArmyActiveColors[i] : ArmyDimColors[i];
            var img = _armyBtns[i].GetComponent<Image>();
            if (img != null) img.color = c;
            var cb = _armyBtns[i].colors;
            cb.normalColor      = c;
            cb.highlightedColor = Color.Lerp(c, Color.white, 0.25f);
            cb.pressedColor     = Color.Lerp(c, Color.black, 0.28f);
            _armyBtns[i].colors = cb;
        }
    }

    // ════════════════════════════════════════════════════════════════════════════
    // Panel builders
    // ════════════════════════════════════════════════════════════════════════════

    // ── Name popup ─────────────────────────────────────────────────────────────
    void BuildNamePopup()
    {
        var overlay = NewPanel(_canvas.gameObject, "NameOverlay",
            V2(0,0), V2(1,1), V2(0.5f,0.5f),
            V2(0,0), V2(0,0), new Color(0,0,0,0.55f));
        _namePopup = overlay;

        var card = NewPanel(overlay, "NameCard",
            V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f),
            V2(0,0), V2(460,300), new Color(0.09f,0.12f,0.20f,0.97f));
        AddPanelOutline(card, new Color(0.35f,0.45f,0.65f));

        var xBtn = NewBtn(card, "X", 18,
            V2(0,1), V2(0,1), V2(0,1), V2(10,-10), V2(30,30),
            new Color(0.40f,0.10f,0.10f));
        xBtn.interactable = false;

        NewTxt(card, "Please enter your name", 26, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-60), V2(420,40));

        var inputBG = new GameObject("InputBG");
        inputBG.transform.SetParent(card.transform, false);
        Rt(inputBG, V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0,20), V2(360,46));
        var inputImg = inputBG.AddComponent<Image>();
        inputImg.color = new Color(0.06f,0.09f,0.16f,1f);

        _nameInput = inputBG.AddComponent<InputField>();
        _nameInput.targetGraphic = inputImg;

        var ph = SubTxt(inputBG, "Name...", 20, TextAnchor.MiddleLeft,
                        V2(0,0), V2(1,1), V2(0,0), V2(8,0), V2(-8,0));
        ph.color     = new Color(1,1,1,0.35f);
        ph.fontStyle = FontStyle.Italic;
        _nameInput.placeholder = ph;

        var it = SubTxt(inputBG, "", 20, TextAnchor.MiddleLeft,
                        V2(0,0), V2(1,1), V2(0,0), V2(8,0), V2(-8,0));
        _nameInput.textComponent = it;

        var selBtn = NewBtn(card, "Select", 22,
            V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0,-78), V2(200,46),
            new Color(0.18f,0.38f,0.18f));
        selBtn.onClick.AddListener(() =>
        {
            string nm = _nameInput.text.Trim();
            if (string.IsNullOrEmpty(nm)) return;
            GameManager.Instance.SetPlayerName(nm);
            _namePopup.SetActive(false);
        });
    }

    // ── Resource window ─────────────────────────────────────────────────────────
    void BuildResourceWindow()
    {
        var panel = NewPanel(_canvas.gameObject, "ResWindow",
            V2(1,1), V2(1,1), V2(1,1),
            V2(-14,-14), V2(210,112), new Color(0.06f,0.09f,0.16f,0.90f));
        AddPanelOutline(panel, new Color(0.30f,0.42f,0.62f));

        _foodTxt = NewTxt(panel, "Food:  0", 20, FontStyle.Normal, TextAnchor.MiddleLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(14,-16), V2(182,28));
        _foodTxt.color = new Color(1.0f, 0.88f, 0.20f);

        _woodTxt = NewTxt(panel, "Wood:  0", 20, FontStyle.Normal, TextAnchor.MiddleLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(14,-50), V2(182,28));
        _woodTxt.color = new Color(0.38f, 0.85f, 0.38f);

        _stoneTxt = NewTxt(panel, "Stone: 0", 20, FontStyle.Normal, TextAnchor.MiddleLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(14,-84), V2(182,28));
        _stoneTxt.color = new Color(0.75f, 0.75f, 0.82f);
    }

    // ── Territory popup ─────────────────────────────────────────────────────────
    // Only the static shell is built here.  All action buttons are spawned
    // dynamically by PopulateGroup() / PopulateTerritory() when a tile is selected.
    void BuildTerritoryPopup()
    {
        var panel = NewPanel(_canvas.gameObject, "TerritoryPopup",
            V2(1,0.5f), V2(1,0.5f), V2(1,0.5f),
            V2(-18,0), V2(275,200), new Color(0.08f,0.11f,0.18f,0.96f));
        AddPanelOutline(panel, new Color(0.30f,0.44f,0.65f));
        _terrPopup = panel;

        var x = NewBtn(panel, "X", 18,
            V2(0,1), V2(0,1), V2(0,1), V2(10,-10), V2(30,30),
            new Color(0.40f,0.10f,0.10f));
        x.onClick.AddListener(() => { panel.SetActive(false); GameManager.Instance.ClearSelection(); });

        NewTxt(panel, "Region", 22, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-40), V2(240,32));

        NewImg(panel, V2(0,1), V2(0,1), V2(0,1), V2(12,-76), V2(251,2),
               new Color(0.30f,0.44f,0.65f,0.55f));

        _terrInfo = NewTxt(panel, "", 19, FontStyle.Normal, TextAnchor.MiddleCenter,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-108), V2(240,28));
        _terrInfo.color = new Color(0.88f,0.88f,0.72f);
    }

    // ── Castle popup ─────────────────────────────────────────────────────────────
    void BuildCastlePopup()
    {
        var panel = NewPanel(_canvas.gameObject, "CastlePopup",
            V2(0,0.5f), V2(0,0.5f), V2(0,0.5f),
            V2(18,0), V2(305,460), new Color(0.08f,0.10f,0.17f,0.96f));
        AddPanelOutline(panel, new Color(0.65f,0.52f,0.20f));
        _castlePopup = panel;

        var x = NewBtn(panel, "X", 18,
            V2(0,1), V2(0,1), V2(0,1), V2(10,-10), V2(30,30),
            new Color(0.40f,0.10f,0.10f));
        x.onClick.AddListener(() => { panel.SetActive(false); GameManager.Instance.ClearSelection(); });

        NewTxt(panel, "Capital", 24, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-40), V2(260,34));

        NewImg(panel, V2(0,1), V2(0,1), V2(0,1), V2(12,-78), V2(281,2),
               new Color(0.65f,0.52f,0.20f,0.55f));

        _ownerTxt = NewTxt(panel, "Owner: -", 19, FontStyle.Normal, TextAnchor.MiddleLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(14,-104), V2(210,26));

        NewTxt(panel, "Castle I", 19, FontStyle.Normal, TextAnchor.MiddleLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(14,-134), V2(210,26));

        var buildToggle = NewBtn(panel, "Build", 17,
            V2(1,1), V2(1,1), V2(1,1), V2(-14,-118), V2(88,38),
            new Color(0.22f,0.32f,0.18f));
        buildToggle.onClick.AddListener(() =>
            _buildSection.SetActive(!_buildSection.activeSelf));

        BuildWallSection(panel);
    }

    void BuildWallSection(GameObject parent)
    {
        var section = NewPanel(parent, "BuildSection",
            V2(0.5f,0f), V2(0.5f,0f), V2(0.5f,0f),
            V2(0,14), V2(281,200), new Color(0.05f,0.07f,0.12f,0.85f));
        _buildSection = section;

        NewTxt(section, "Build", 18, FontStyle.Bold, TextAnchor.MiddleLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(10,-8), V2(150,28));

        var card = NewPanel(section, "WallCard",
            V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f),
            V2(0,-16), V2(255,130), new Color(0.12f,0.15f,0.22f,1f));
        AddPanelOutline(card, new Color(0.38f,0.48f,0.68f,0.65f));

        NewTxt(card, "Wall", 20, FontStyle.Bold, TextAnchor.UpperLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(10,-8), V2(120,28));

        NewTxt(card, "Cost:", 16, FontStyle.Normal, TextAnchor.MiddleLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(10,-48), V2(90,22));
        NewTxt(card, "10 Stone", 15, FontStyle.Normal, TextAnchor.MiddleLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(10,-72), V2(110,20));
        NewTxt(card, "15 Wood",  15, FontStyle.Normal, TextAnchor.MiddleLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(10,-96), V2(110,20));

        _wallBuildBtn = NewBtn(card, "Build", 16,
            V2(1,0.5f), V2(1,0.5f), V2(1,0.5f), V2(-10,0), V2(78,48),
            new Color(0.18f,0.28f,0.18f));
        _wallBuildBtn.onClick.AddListener(() =>
        {
            if (GameManager.Instance.CanBuildWall()) GameManager.Instance.BuildWall();
        });

        _wallCountdownTxt = NewTxt(card, "5", 28, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(1,0.5f), V2(1,0.5f), V2(1,0.5f), V2(-10,0), V2(78,48));
        _wallCountdownTxt.color = new Color(1f,0.82f,0.18f);
        _wallCountdownTxt.gameObject.SetActive(false);

        _wallBuiltTxt = NewTxt(card, "Built", 17, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(1,0.5f), V2(1,0.5f), V2(1,0.5f), V2(-10,0), V2(78,48));
        _wallBuiltTxt.color = new Color(0.38f,0.85f,0.38f);
        _wallBuiltTxt.gameObject.SetActive(false);
    }

    // ── Army HUD (bottom-centre) ───────────────────────────────────────────────
    void BuildArmyHUD()
    {
        var panel = NewPanel(_canvas.gameObject, "ArmyHUD",
            V2(0.5f,0f), V2(0.5f,0f), V2(0.5f,0f),
            V2(0,14), V2(310,68), new Color(0.05f,0.07f,0.13f,0.88f));
        AddPanelOutline(panel, new Color(0.30f,0.38f,0.55f));

        string[] labels = { "Army 1", "Army 2" };
        float[] xOffsets = { -78f, 78f };

        for (int i = 0; i < 2; i++)
        {
            int idx = i; // capture for lambda
            _armyBtns[i] = NewBtn(panel, labels[i], 18,
                V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f),
                V2(xOffsets[i], 0f), V2(130,48),
                ArmyDimColors[i]);
            _armyBtns[i].onClick.AddListener(() => GameManager.Instance.SelectArmy(idx));
        }
    }

    // ════════════════════════════════════════════════════════════════════════════
    // Factory helpers — all use POINT anchors
    // ════════════════════════════════════════════════════════════════════════════

    Font GetFont()
    {
        var f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        return f != null ? f : Resources.GetBuiltinResource<Font>("Arial.ttf");
    }

    void EnsureEventSystem()
    {
        if (FindFirstObjectByType<EventSystem>() != null) return;
        var go = new GameObject("EventSystem");
        go.AddComponent<EventSystem>();
        go.AddComponent<StandaloneInputModule>();
    }

    void BuildCanvas()
    {
        var go   = new GameObject("Canvas");
        _canvas  = go.AddComponent<Canvas>();
        _canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 10;
        var sc = go.AddComponent<CanvasScaler>();
        sc.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        sc.referenceResolution = new Vector2(1920f, 1080f);
        sc.matchWidthOrHeight  = 0.5f;
        go.AddComponent<GraphicRaycaster>();
    }

    GameObject NewPanel(GameObject parent, string name,
                        Vector2 ancMin, Vector2 ancMax, Vector2 pivot,
                        Vector2 pos, Vector2 size, Color bgColor)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent.transform, false);
        Rt(go, ancMin, ancMax, pivot, pos, size);
        go.AddComponent<Image>().color = bgColor;
        return go;
    }

    void NewImg(GameObject parent,
                Vector2 ancMin, Vector2 ancMax, Vector2 pivot,
                Vector2 pos, Vector2 size, Color color)
    {
        var go = new GameObject("Img");
        go.transform.SetParent(parent.transform, false);
        Rt(go, ancMin, ancMax, pivot, pos, size);
        go.AddComponent<Image>().color = color;
    }

    Text NewTxt(GameObject parent, string text, int fs, FontStyle style,
                TextAnchor align,
                Vector2 ancMin, Vector2 ancMax, Vector2 pivot,
                Vector2 pos, Vector2 size)
    {
        var go = new GameObject(text.Length > 16 ? text.Substring(0, 16) : text);
        go.transform.SetParent(parent.transform, false);
        Rt(go, ancMin, ancMax, pivot, pos, size);
        var t = go.AddComponent<Text>();
        t.text = text; t.font = _font; t.fontSize = fs;
        t.fontStyle = style; t.alignment = align; t.color = Color.white;
        var ol = go.AddComponent<Outline>();
        ol.effectColor    = new Color(0, 0, 0, 0.80f);
        ol.effectDistance = V2(1, -1);
        return t;
    }

    Button NewBtn(GameObject parent, string label, int fs,
                  Vector2 ancMin, Vector2 ancMax, Vector2 pivot,
                  Vector2 pos, Vector2 size, Color normalColor)
    {
        var go = new GameObject(label + "Btn");
        go.transform.SetParent(parent.transform, false);
        Rt(go, ancMin, ancMax, pivot, pos, size);
        var img = go.AddComponent<Image>(); img.color = normalColor;
        var btn = go.AddComponent<Button>(); btn.targetGraphic = img;
        var cb  = btn.colors;
        cb.normalColor      = normalColor;
        cb.highlightedColor = Color.Lerp(normalColor, Color.white, 0.22f);
        cb.pressedColor     = Color.Lerp(normalColor, Color.black, 0.28f);
        cb.disabledColor    = new Color(0.22f, 0.22f, 0.22f, 0.55f);
        cb.colorMultiplier  = 1f;
        btn.colors = cb;

        var lgo = new GameObject("Lbl");
        lgo.transform.SetParent(go.transform, false);
        var lrt = lgo.AddComponent<RectTransform>();
        lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
        lrt.offsetMin = new Vector2(4, 2); lrt.offsetMax = new Vector2(-4, -2);
        var lt = lgo.AddComponent<Text>();
        lt.text = label; lt.font = _font; lt.fontSize = fs;
        lt.alignment = TextAnchor.MiddleCenter; lt.color = Color.white;
        return btn;
    }

    Text SubTxt(GameObject parent, string text, int fs, TextAnchor align,
                Vector2 ancMin, Vector2 ancMax, Vector2 pivot,
                Vector2 offsetMin, Vector2 offsetMax)
    {
        var go = new GameObject("Sub_" + text);
        go.transform.SetParent(parent.transform, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = ancMin; rt.anchorMax = ancMax; rt.pivot = pivot;
        rt.offsetMin = offsetMin; rt.offsetMax = offsetMax;
        var t = go.AddComponent<Text>();
        t.text = text; t.font = _font; t.fontSize = fs;
        t.alignment = align; t.color = Color.white;
        return t;
    }

    void AddPanelOutline(GameObject go, Color color)
    {
        var ol = go.AddComponent<Outline>();
        ol.effectColor    = color;
        ol.effectDistance = new Vector2(2, -2);
    }

    static void Rt(GameObject go, Vector2 ancMin, Vector2 ancMax, Vector2 pivot,
                   Vector2 pos, Vector2 size)
    {
        var rt = go.GetComponent<RectTransform>();
        if (rt == null) rt = go.AddComponent<RectTransform>();
        rt.anchorMin = ancMin; rt.anchorMax = ancMax; rt.pivot = pivot;
        rt.anchoredPosition = pos; rt.sizeDelta = size;
    }

    static Vector2 V2(float x, float y) => new Vector2(x, y);
}
