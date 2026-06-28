using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using System.Collections;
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
///
/// P1 overhaul: districts / develop-zoom / wedge build menus removed. A hex holds at
/// most one whole-hex SETTLEMENT (Town / Keep / Capital, 5 tiers). The UI now offers:
///   • a settlement chooser (Town / Keep) on an owned empty hex,
///   • a unified settlement scroll (stats + upgrade + abandon) on any settlement,
///   • a "Found Capital" action before the capital exists,
///   • People / Army-cap rows in the resource HUD.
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
    private Text _foodTxt, _woodTxt, _stoneTxt, _goldTxt, _manaTxt;
    private Text _metalTxt;                       // R6 — 6th resource (read from gm.Metal)
    private Text _peopleTxt, _armyTxt;
    private Text _starveTxt;   // red starvation warning under the People/Army rows
    // Procedural resource glyphs (drawn white, tinted to each resource colour at use).
    private Sprite _rIcnFood, _rIcnWood, _rIcnStone, _rIcnGold, _rIcnMana, _rIcnPeople, _rIcnArmy;
    private Sprite _rIcnMetal;                     // R6 — Metal ingot glyph

    // ── Territory popup ───────────────────────────────────────────────────────
    private GameObject     _terrPopup;
    private Text           _terrTitle;
    private Text           _terrInfo;
    private Button         _harvestBtn;   // kept for legacy refresh path (individual tile)
    private Button         _moveBtn;
    private Button         _occupyBtn;
    private HexTile        _popupTile;
    private TerritoryGroup _popupGroup;
    private List<GameObject> _dynamicBtnGOs = new List<GameObject>();

    // ── Settlement chooser (Town / Keep on an owned empty hex) ──────────────────
    private GameObject _chooserPopup;
    private HexTile    _chooserTile;
    private readonly List<GameObject> _chooserBtnGOs = new List<GameObject>();

    // ── Settlement / upgrade scroll (built or under-construction settlement) ────
    private GameObject _settlePopup;
    private Text       _settleTitle, _settleSubtitle;
    private Text       _settleCountdownTxt;   // live build/upgrade countdown
    private HexTile    _settleTile;
    private SlotState  _settleShownState = SlotState.Empty;
    private readonly List<GameObject> _settleBodyGOs = new List<GameObject>();
    private GameObject _settleContent;   // scroll content body items are parented here
    private readonly Dictionary<string,bool> _settleCollapse = new Dictionary<string,bool>(); // group key → collapsed (reset on new selection)

    // Wall card sub-elements (capital only; rebuilt as part of the scroll body)
    private Button _wallBuildBtn;
    private Text   _wallCountdownTxt;
    private Text   _wallBuiltTxt;
    private GameManager.WallState _lastWallState = GameManager.WallState.NotBuilt;

    // ── Army HUD (bottom centre) ──────────────────────────────────────────────
    private GameObject _armyHUD;
    private Button[] _armyBtns = new Button[2];

    // ── R4: army-management menu ────────────────────────────────────────────────
    private GameObject _armyMenu;
    private Text       _armyMenuReadout;
    private Button[]   _menuArmyBtns = new Button[2];
    private int        _menuArmyIdx;            // army being raised into / disbanded from
    private HexTile    _raisePoint;             // selected settlement to raise from
    private readonly List<GameObject> _armyMenuBodyGOs = new List<GameObject>();
    private GameObject _armyMenuContent;        // scroll content for the recruit lists
    private HexTile    _lastSettleClickTile;    // double-click → FocusHex tracking
    private float      _lastSettleClickTime;

    // R6 — slider-based recruit trainer (replaces per-unit Raise/-1 buttons).
    private readonly Dictionary<UnitData.UnitType, Slider> _recruitSliders   = new Dictionary<UnitData.UnitType, Slider>();
    private readonly Dictionary<UnitData.UnitType, Text>   _recruitCountTxts = new Dictionary<UnitData.UnitType, Text>();
    private Image _capBarFill;                  // capacity bar fill (allocated/used men)
    private Text  _capBarTxt;
    private float _capBarFullW;                 // full pixel width the fill maps to
    private bool  _recruitSliderGuard;          // re-entrancy guard while clamping sliders

    private static readonly UnitData.UnitType[] AllUnitTypes =
    {
        UnitData.UnitType.Swordsman, UnitData.UnitType.Spearman, UnitData.UnitType.Archer,
        UnitData.UnitType.Knight,    UnitData.UnitType.Siege,    UnitData.UnitType.Mage,
    };

    // ── Army action bar (Move / Camp / Occupy) ─────────────────────────────────
    private GameObject _actionBar;
    private Button     _campBtn;
    private Image      _campBtnIcon;
    private Sprite     _icnMove, _icnCamp, _icnDismantle, _icnOccupy;
    private GameObject _btnTooltip;  private Text _btnTooltipTxt;
    // Reusable confirm box
    private GameObject _confirmBox;  private Text _confirmText;  private System.Action _confirmYes;

    // ── Capital-site start flow ─────────────────────────────────────────────────
    private GameObject _capitalPrompt;   // top-centre "Select a hex to found your capital."
    private Button     _foundCapBtn;     // floating "Found Capital Here" pinned over the chosen hex
    private HexTile    _capitalSite;     // the valid hex currently offered (null = none)

    // Stored so it can be unsubscribed in OnDestroy (anonymous lambdas can't be).
    private System.Action<HexTile> _onTerritoryOccupied;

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

    // ── Hover name label (top-centre) ───────────────────────────────────────────
    private Text _hoverLabel;
    private int  _lastFood = int.MinValue, _lastWood = int.MinValue,
                 _lastStone = int.MinValue, _lastGold = int.MinValue, _lastMana = int.MinValue,
                 _lastMetal = int.MinValue,
                 _lastPeople = int.MinValue, _lastArmy = int.MinValue;

    // HUD value labels whose user has tapped to show the FULL comma'd number
    // (e.g. "1,250,000") instead of the abbreviated "1.2m". Default off → Fmt.
    private readonly HashSet<Text> _resFull = new HashSet<Text>();

    // ── Lifecycle ─────────────────────────────────────────────────────────────

    void Awake()
    {
        EnsureEventSystem();
        _font = GetFont();
        BuildCanvas();
        BuildNamePopup();
        BuildResourceWindow();
        BuildTerritoryPopup();
        BuildChooserPopup();
        BuildSettlementPopup();
        BuildArmyHUD();
        BuildArmyMenu();
        BuildHoverLabel();
        BuildActionBar();
        BuildConfirmBox();
        BuildCapitalPrompt();
        BuildFoundCapitalButton();

        _terrPopup   .SetActive(false);
        _chooserPopup.SetActive(false);
        _settlePopup .SetActive(false);
        _actionBar   .SetActive(false);
        _confirmBox  .SetActive(false);
        _btnTooltip  .SetActive(false);
        _capitalPrompt.SetActive(false);
        _foundCapBtn .gameObject.SetActive(false);
        _armyMenu    .SetActive(false);
        // Army HUD + action bar stay hidden until the capital is founded (new start-flow).
        _armyHUD     .SetActive(false);
    }

    void Start()
    {
        var gm = GameManager.Instance;
        gm.OnTileSelected         += OnTileSelected;
        gm.OnSelectionCleared     += OnSelectionCleared;
        gm.OnResourcesChanged     += OnResourcesChanged;
        gm.OnPopulationChanged    += OnPopulationChanged;
        gm.OnWallStateChanged     += OnWallStateChanged;
        _onTerritoryOccupied = _ => RepopulateCurrentPopup();
        gm.OnTerritoryOccupied    += _onTerritoryOccupied;
        gm.OnArmySelected         += RefreshArmyHUD;
        gm.OnArmiesChanged        += OnArmiesChanged;
        gm.OnOwnedHexClicked      += OnOwnedHexClicked;
        gm.OnSettlementChanged    += OnSettlementChanged;
        gm.OnBuildingsChanged     += OnBuildingsChanged;
        gm.OnHexHovered           += OnHexHovered;
        gm.OnMoveConfirmRequested += OnMoveConfirmRequested;
        gm.OnArmyCampChanged      += OnArmyCampChanged;
        gm.OnAwaitingCapitalSite  += OnAwaitingCapitalSite;
        gm.OnCapitalSitePicked    += OnCapitalSitePicked;

        // GameManager.Start (exec order -50) fires OnAwaitingCapitalSite before we subscribed
        // (we are -30). If gameplay is somehow already live and no capital exists, show the
        // prompt now; otherwise the name-submit handler reveals it once the player has a name.
        if (!gm.CapitalFounded && gm.GameplayEnabled) ShowCapitalPrompt();

        _namePopup.SetActive(true);
        // GameManager.Start (exec order -50) already seeded stockpile and population and
        // fired the change events before we subscribed, so read the current values directly.
        UpdateResourceDisplay(gm.Food, gm.Wood, gm.Stone, gm.Gold, gm.Mana);
        UpdatePopulationDisplay(gm.People, gm.PopCap, gm.ArmyCap);
        RefreshArmyHUD(0);  // Army 0 is selected at start
        RefreshArmyHUDVisibility();   // hidden until an army-with-men or a Barracks exists
    }

    void OnDestroy()
    {
        var gm = GameManager.Instance;
        if (gm == null) return;
        gm.OnTileSelected         -= OnTileSelected;
        gm.OnSelectionCleared     -= OnSelectionCleared;
        if (_onTerritoryOccupied != null) gm.OnTerritoryOccupied -= _onTerritoryOccupied;
        gm.OnResourcesChanged     -= OnResourcesChanged;
        gm.OnPopulationChanged    -= OnPopulationChanged;
        gm.OnWallStateChanged     -= OnWallStateChanged;
        gm.OnArmySelected         -= RefreshArmyHUD;
        gm.OnArmiesChanged        -= OnArmiesChanged;
        gm.OnOwnedHexClicked      -= OnOwnedHexClicked;
        gm.OnSettlementChanged    -= OnSettlementChanged;
        gm.OnBuildingsChanged     -= OnBuildingsChanged;
        gm.OnHexHovered           -= OnHexHovered;
        gm.OnMoveConfirmRequested -= OnMoveConfirmRequested;
        gm.OnArmyCampChanged      -= OnArmyCampChanged;
        gm.OnAwaitingCapitalSite  -= OnAwaitingCapitalSite;
        gm.OnCapitalSitePicked    -= OnCapitalSitePicked;
    }

    // ── Capital-site start flow ─────────────────────────────────────────────────

    // GameManager asks the player to choose where the capital goes.
    void OnAwaitingCapitalSite()
    {
        if (!GameManager.Instance.CapitalFounded) ShowCapitalPrompt();
    }

    // A pre-capital hex was clicked: non-null = valid site → offer the floating button;
    // null = invalid/cleared → hide it.
    void OnCapitalSitePicked(HexTile hex)
    {
        if (hex == null)
        {
            _capitalSite = null;
            if (_foundCapBtn != null) _foundCapBtn.gameObject.SetActive(false);
            return;
        }
        _capitalSite = hex;
        if (_foundCapBtn != null)
        {
            _foundCapBtn.gameObject.SetActive(true);
            PositionFoundButton();   // pin over the hex immediately (LateUpdate keeps it there)
        }
    }

    void ShowCapitalPrompt() { if (_capitalPrompt != null) _capitalPrompt.SetActive(true); }
    void HideCapitalPrompt() { if (_capitalPrompt != null) _capitalPrompt.SetActive(false); }

    // Capital finished founding → drop the start-flow UI and reveal the army HUD + action bar.
    void OnCapitalFounded()
    {
        HideCapitalPrompt();
        _capitalSite = null;
        if (_foundCapBtn != null) _foundCapBtn.gameObject.SetActive(false);
        // Army HUD stays hidden until the player has an army with men OR a Barracks to recruit from
        // (so the empty widget doesn't clutter the screen). Action bar reveals with the capital.
        if (_actionBar != null) _actionBar.SetActive(true);
        RefreshArmyHUDVisibility();
        RefreshArmyHUD(0);
    }

    /// <summary>Shows the persistent Army HUD only when it's relevant: the player has an army with
    /// men, or at least one Barracks settlement (so recruiting is still reachable). Hidden otherwise.</summary>
    void RefreshArmyHUDVisibility()
    {
        if (_armyHUD == null) return;
        var gm = GameManager.Instance;
        if (gm == null) return;

        bool hasMen = false;
        var a0 = gm.GetArmy(0); var a1 = gm.GetArmy(1);
        if (a0 != null && a0.TotalMen > 0) hasMen = true;
        if (a1 != null && a1.TotalMen > 0) hasMen = true;
        bool hasBarracks = gm.RaisePoints().Count > 0;

        _armyHUD.SetActive(gm.CapitalFounded && (hasMen || hasBarracks));
    }

    // Keeps the floating "Found Capital Here" button pinned over its hex while visible.
    void LateUpdate()
    {
        if (_foundCapBtn == null || !_foundCapBtn.gameObject.activeSelf) return;
        if (_capitalSite == null) { _foundCapBtn.gameObject.SetActive(false); return; }
        PositionFoundButton();
    }

    void PositionFoundButton()
    {
        if (_foundCapBtn == null || _capitalSite == null || _canvas == null) return;
        var cam = Camera.main;
        if (cam == null) return;
        Vector3 world  = _capitalSite.transform.position + Vector3.up * 2.4f;   // float clearly above the hex
        Vector3 screen = cam.WorldToScreenPoint(world);
        if (screen.z < 0f) { _foundCapBtn.gameObject.SetActive(false); return; }   // behind camera
        // nudge up a touch more in screen space so the button clears the hex silhouette
        screen.y += 26f;
        var canvasRect = _canvas.transform as RectTransform;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screen, null, out Vector2 local);
        _foundCapBtn.GetComponent<RectTransform>().anchoredPosition = local;
    }

    // ── Hover name label (top-centre) ───────────────────────────────────────────
    void OnHexHovered(HexTile tile)
    {
        if (_hoverLabel == null) return;
        string n = HexName(tile);
        _hoverLabel.transform.parent.gameObject.SetActive(!string.IsNullOrEmpty(n));
        _hoverLabel.text = n;
    }

    static string HexName(HexTile t)
    {
        if (t == null) return "";
        // Any settlement still being built or upgraded reads as "Building…".
        if (t.HasSettlement && t.SettleState == SlotState.UnderConstruction) return "Building…";
        // Capital: show the tier's display name (e.g. "Royal Seat"), not a flat "Capital".
        if (t.HasCastle) return Settlements.Get(SettleKind.Capital, t.SettleTier).DisplayName;
        if (t.HasSettlement && t.SettleState == SlotState.Built)
            return Settlements.Get(t.Settle, t.SettleTier).DisplayName;
        if (t.Type == TerritoryType.Ocean) return "Ocean";
        if (t.Type == TerritoryType.Lake)  return "Lake";
        if (t.Type == TerritoryType.River) return t.IsFord ? "Ford" : "River";
        // Base terrain label from the biome (M1) — mountains/foothills/snow take priority
        // over the flat biome name, then fall through to the per-biome label.
        string res;
        if (t.Snow)                  res = "Snowy Peak";
        else if (t.IsMountain && t.IsWall) res = "Mountains (impassable)";
        else if (t.IsMountain)       res = "Foothills";
        else
        {
            switch (t.Biome)
            {
                case BiomeType.Forest:   res = "Forest";   break;
                case BiomeType.Hills:    res = "Hills";    break;
                case BiomeType.Mountain: res = "Mountains"; break;
                case BiomeType.Desert:   res = "Desert";   break;
                case BiomeType.Tundra:   res = "Tundra";   break;
                case BiomeType.Oasis:    res = "Oasis";    break;
                case BiomeType.Plains:
                default:                 res = "Plains";   break;
            }
        }
        // Optional resource sub-detail (e.g. "Forest · Wood").
        string resDetail = t.Resource == ResourceType.Wheat ? "Wheat"
                         : t.Resource == ResourceType.Tree  ? "Wood"
                         : t.Resource == ResourceType.Rock  ? "Stone" : null;
        if (!string.IsNullOrEmpty(resDetail)) res += " · " + resDetail;
        string own = t.IsOwned ? "  (Owned)" : t.HasBeast ? "  (Enemy Camp)" : "";
        return res + own;
    }

    // ── Event handlers ────────────────────────────────────────────────────────

    void OnTileSelected(HexTile tile)
    {
        // Any settlement (capital, town, keep — built or under construction) opens the scroll.
        if (tile != null && tile.HasSettlement)
        {
            _terrPopup.SetActive(false);
            HideChooser();
            ClearDynamicButtons();
            PopulateSettlement(tile);
            PopIn(_settlePopup);
            return;
        }

        _settlePopup.SetActive(false);
        _popupTile  = tile;
        _popupGroup = GameManager.Instance.SelectedGroup;

        if (_popupGroup != null)
        {
            _terrPopup.SetActive(false);
            ClearDynamicButtons();
            // Neutral camp (garrison) → attack/details; otherwise harvest + move (+ found capital).
            PopulateGroup(_popupGroup);
            PopIn(_terrPopup);
        }
        else
        {
            PopulateTerritory(tile);
            PopIn(_terrPopup);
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
        _settlePopup.SetActive(false);
        HideChooser();
        _popupGroup = null;
        _popupTile  = null;
    }

    void OnResourcesChanged(int f, int w, int s, int g, int m)
    {
        UpdateResourceDisplay(f, w, s, g, m);
        RefreshWallBuildButton();
        // Affordability of chooser / upgrade buttons may have changed.
        if (_chooserPopup != null && _chooserPopup.activeSelf && _chooserTile != null)
            PopulateChooser(_chooserTile);
        if (_settlePopup != null && _settlePopup.activeSelf && _settleTile != null
            && _settleShownState == SlotState.Built)
            PopulateSettlement(_settleTile);
    }

    void OnWallStateChanged(GameManager.WallState state, int countdown)
    {
        _lastWallState = state;
        if (_wallBuildBtn == null) return;   // wall card not currently built (scroll closed / non-capital)

        bool isNot   = state == GameManager.WallState.NotBuilt;
        bool isConst = state == GameManager.WallState.UnderConstruction;
        bool isBuilt = state == GameManager.WallState.Built;

        _wallBuildBtn    .gameObject.SetActive(isNot);
        _wallCountdownTxt.gameObject.SetActive(isConst);
        _wallBuiltTxt    .gameObject.SetActive(isBuilt);

        if (isNot)   RefreshWallBuildButton();
        if (isConst) _wallCountdownTxt.text = countdown.ToString();
    }

    // settlement build/upgrade state change: hex, kind, target tier, state, countdown secs
    void OnSettlementChanged(HexTile hex, SettleKind kind, int tier, SlotState state, int secs)
    {
        // New start-flow: the capital just finished founding → reveal the army UI.
        if (kind == SettleKind.Capital && state == SlotState.Built
            && GameManager.Instance != null && GameManager.Instance.CapitalFounded)
            OnCapitalFounded();

        RefreshArmyHUDVisibility();   // settlement built/abandoned can add/remove a Barracks RaisePoint

        if (_settlePopup == null || !_settlePopup.activeSelf || _settleTile != hex) return;

        if (state == SlotState.Empty)
        {
            // Abandoned (or cleared) — close the scroll.
            _settlePopup.SetActive(false);
            return;
        }

        if (state == SlotState.UnderConstruction)
        {
            if (_settleShownState != SlotState.UnderConstruction)
            {
                PopulateSettlement(hex);   // switch to the construction view
            }
            else if (_settleCountdownTxt != null)
            {
                _settleCountdownTxt.text = secs + "s";
            }
            return;
        }

        // Built → rebuild the scroll with the new tier's stats + upgrade options.
        PopulateSettlement(hex);
    }

    // R2 — a settlement's internal buildings changed; refresh the open scroll if it's this hex.
    void OnBuildingsChanged(HexTile hex)
    {
        RefreshArmyHUDVisibility();   // a Barracks may have just been built → reveal the HUD
        if (_armyMenu != null && _armyMenu.activeSelf) PopulateArmyMenu();   // RaisePoints may have changed
        if (_settlePopup == null || !_settlePopup.activeSelf || _settleTile != hex) return;
        if (_settleShownState == SlotState.Built) PopulateSettlement(hex);
    }

    // ── Territory / Group popup population ────────────────────────────────────

    /// <summary>Routes to neutral-camp or owned/empty-group display depending on state.</summary>
    void PopulateGroup(TerritoryGroup group)
    {
        ClearDynamicButtons();

        if (_terrTitle != null)
        {
            string nm = HexName(group.GetRepresentativeTile());
            _terrTitle.text = string.IsNullOrEmpty(nm) ? "Region" : nm;
        }

        bool hasLivingGarrison = group.Garrison.Exists(u => u.IsAlive);
        if (!group.IsOwned && hasLivingGarrison)
            PopulateNeutralCamp(group);
        else
            PopulateOwnedGroup(group);
    }

    // ── Neutral camp (unowned + has garrison) ─────────────────────────────────

    void PopulateNeutralCamp(TerritoryGroup group)
    {
        // R5 — sum MEN per type (regiments hold headcount), not entries.
        int sw = 0, ar = 0;
        foreach (var u in group.Garrison)
        {
            if (!u.IsAlive) continue;
            if (u.Type == UnitData.UnitType.Swordsman) sw += u.Men; else ar += u.Men;
        }
        _terrInfo.text = $"Swordsmen: {UINum.Fmt(sw)}  |  Archers: {UINum.Fmt(ar)}";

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

    // ── Owned / empty group (resources + Move Army + Found Capital) ─────────────

    void PopulateOwnedGroup(TerritoryGroup group)
    {
        // R0: resource-tile harvest removed — owned regions no longer list "Get <resource>"
        // buttons. Income comes from settlements (and, from R3, small-hex extractors).
        _terrInfo.text = "Owned territory";

        // ── Resize panel (single Move Army button) ─────────────────────────────
        const int   btnTotal = 1;
        const float btnH     = 44f;
        const float btnGap   = 7f;
        float panelH    = 130f + btnTotal * (btnH + btnGap) + 18f;   // btnGap retained for layout parity
        var   rt        = _terrPopup.GetComponent<RectTransform>();
        rt.sizeDelta    = new Vector2(275f, panelH);

        float yOff = -136f;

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

    /// <summary>Fallback for ungrouped individual tiles.</summary>
    void PopulateTerritory(HexTile tile)
    {
        ClearDynamicButtons();

        if (_terrTitle != null)
        {
            string nm = HexName(tile);
            _terrTitle.text = string.IsNullOrEmpty(nm) ? "Region" : nm;
        }

        bool isLand = tile.Type == TerritoryType.Land;

        if      (tile.Resource == ResourceType.Wheat) _terrInfo.text = $"Food:  {UINum.Fmt(tile.ResourceValue)}";
        else if (tile.Resource == ResourceType.Tree)  _terrInfo.text = $"Wood:  {UINum.Fmt(tile.ResourceValue)}";
        else if (tile.Resource == ResourceType.Rock)  _terrInfo.text = $"Stone: {UINum.Fmt(tile.ResourceValue)}";
        else if (tile.Type == TerritoryType.Ocean)    _terrInfo.text = "Ocean (impassable)";
        else if (tile.Type == TerritoryType.Lake)     _terrInfo.text = "Lake (impassable)";
        else                                          _terrInfo.text = "Empty";

        // Compute panel height based on visible buttons
        int   btnCount = 0;
        if (isLand) btnCount++;                                        // Move Army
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
        if (_popupGroup != null)      PopulateGroup(_popupGroup);
        else if (_popupTile != null)  PopulateTerritory(_popupTile);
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

    // ── Settlement chooser ──────────────────────────────────────────────────────

    void OnOwnedHexClicked(HexTile tile)
    {
        _chooserTile = tile;
        _terrPopup  .SetActive(false);
        _settlePopup.SetActive(false);
        PopulateChooser(tile);
        PopIn(_chooserPopup);
    }

    void PopulateChooser(HexTile tile)
    {
        foreach (var go in _chooserBtnGOs) if (go != null) Destroy(go);
        _chooserBtnGOs.Clear();

        float y = -86f;
        // Mine is no longer a buildable settlement kind (mountains develop via plots instead).
        if (!tile.IsMountain)
        {
            y = AddChooserCard(tile, SettleKind.Town, "Money (Mana) + People. No upkeep.", y);
            y = AddChooserCard(tile, SettleKind.Keep, "Housing + Army cap. Costs food upkeep.", y);
        }

        // R3 — "Develop Plots": drill into this owned hex to build resource structures on its 7 plots.
        if (StructureCatalog.AnyBuildable(tile))
        {
            var dev = NewBtn(_chooserPopup, "Develop Plots", 16,
                V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0, y), V2(312f, 50f),
                new Color(0.18f,0.30f,0.40f));
            var t_ = tile;
            dev.onClick.AddListener(() =>
            {
                HideChooser();
                GameManager.Instance.ManagePlots(t_);
            });
            _chooserBtnGOs.Add(dev.gameObject);
            y -= 60f;
        }

        var rt = _chooserPopup.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(340f, -y + 16f);
    }

    float AddChooserCard(HexTile tile, SettleKind kind, string desc, float y)
    {
        var gm  = GameManager.Instance;
        var t1  = Settlements.Get(kind, 1);
        bool can = gm.CanBuildSettlement(kind, tile);

        const float CARD_H = 146f;
        var card = NewPanel(_chooserPopup, t1.DisplayName + "Card",
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0, y), V2(312f, CARD_H),
            can ? new Color(0.12f,0.16f,0.24f,1f) : new Color(0.14f,0.14f,0.16f,1f));
        AddPanelOutline(card, new Color(0.38f,0.48f,0.68f,0.6f));
        _chooserBtnGOs.Add(card);

        var name = NewTxt(card, t1.DisplayName, 18, FontStyle.Bold, TextAnchor.UpperLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(12,-8), V2(210,24));
        name.color = new Color(0.92f,0.90f,0.74f);

        var d = NewTxt(card, desc, 13, FontStyle.Normal, TextAnchor.UpperLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(12,-34), V2(216,34));
        d.color = new Color(0.78f,0.80f,0.70f);

        // Headline tier-1 figures (only the non-zero ones).
        var stats = NewTxt(card, TierHeadline(t1), 13, FontStyle.Bold, TextAnchor.UpperLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(12,-70), V2(290,20));
        stats.color = new Color(0.70f,0.86f,0.66f);

        var cost = NewTxt(card, "Cost: " + TierCostString(t1), 13, FontStyle.Normal, TextAnchor.UpperLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(12,-92), V2(290,20));
        cost.color = new Color(0.82f,0.80f,0.62f);

        // When the Build button is disabled by cost, spell out the shortfall.
        if (!can)
        {
            string need = CostShortfall(t1);
            if (!string.IsNullOrEmpty(need))
            {
                var hint = NewTxt(card, need, 13, FontStyle.Bold, TextAnchor.UpperLeft,
                    V2(0,1), V2(0,1), V2(0,1), V2(12,-114), V2(290,20));
                hint.color = new Color(0.95f,0.45f,0.40f);
            }
        }

        var btn = NewBtn(card, "Build", 16,
            V2(1,0.5f), V2(1,0.5f), V2(1,0.5f), V2(-10,0), V2(80,54),
            can ? new Color(0.20f,0.40f,0.20f) : new Color(0.30f,0.30f,0.30f));
        btn.interactable = can;
        var k = kind; var t_ = tile;
        btn.onClick.AddListener(() =>
        {
            if (GameManager.Instance.CanBuildSettlement(k, t_))
            {
                GameManager.Instance.StartSettlement(k, t_);
                HideChooser();
            }
        });
        _chooserBtnGOs.Add(btn.gameObject);

        return y - (CARD_H + 10f);
    }

    void HideChooser()
    {
        if (_chooserPopup != null) _chooserPopup.SetActive(false);
    }

    // ── Settlement / upgrade scroll ─────────────────────────────────────────────

    void PopulateSettlement(HexTile tile)
    {
        bool newTile = _settleTile != tile;
        _settleTile = tile;
        if (newTile) _settleCollapse.Clear();   // fresh selection → start with all groups expanded
        foreach (var go in _settleBodyGOs) if (go != null) Destroy(go);
        _settleBodyGOs.Clear();
        _wallBuildBtn = null; _wallCountdownTxt = null; _wallBuiltTxt = null;
        _settleCountdownTxt = null;

        var gm  = GameManager.Instance;
        bool isCapital = tile.Settle == SettleKind.Capital;
        var  cur = Settlements.Get(tile.Settle, tile.SettleTier);

        _settleTitle.text    = cur.DisplayName;
        _settleSubtitle.text = $"{Settlements.TreeName(tile.Settle)} — Tier {tile.SettleTier}/{Settlements.MAX_TIER}";

        float y = -10f;   // content-relative (header lives above the scroll area now)

        if (tile.SettleState == SlotState.UnderConstruction)
        {
            bool founding = isCapital && !gm.CapitalFounded;
            var hdr = NewTxt(_settleContent, founding ? "Founding..." : "Building...", 18,
                FontStyle.Bold, TextAnchor.MiddleCenter,
                V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0, y), V2(270, 26));
            hdr.color = new Color(0.92f,0.86f,0.55f);
            _settleBodyGOs.Add(hdr.gameObject);
            y -= 36f;

            _settleCountdownTxt = NewTxt(_settleContent, Mathf.CeilToInt(tile.SettleTimeRemaining) + "s", 32,
                FontStyle.Bold, TextAnchor.MiddleCenter,
                V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0, y), V2(270, 44));
            _settleCountdownTxt.color = new Color(1f,0.82f,0.18f);
            _settleBodyGOs.Add(_settleCountdownTxt.gameObject);
            y -= 56f;
        }
        else
        {
            // ── Current per-tick stats (hide zero rows; show next-tier gain) ───
            bool hasNext = !Settlements.IsMaxTier(tile.SettleTier);
            var  nxt     = hasNext ? Settlements.Get(tile.Settle, tile.SettleTier + 1) : cur;

            // R1 — this settlement's OWN population (grows toward its Housing cap).
            y = AddStatLine($"Population:  {UINum.Fmt(tile.SettlePopulation)} / {UINum.Fmt(cur.Housing)}", y,
                            new Color(0.72f, 0.88f, 0.72f));
            y = AddIntStatRow("Gold",         cur.GoldIncome,   nxt.GoldIncome,   hasNext, true,  "/t", y);
            y = AddIntStatRow("Food",         cur.FoodIncome,   nxt.FoodIncome,   hasNext, true,  "/t", y);
            y = AddIntStatRow("Housing",      cur.Housing,      nxt.Housing,      hasNext, false, "",   y);
            y = AddIntStatRow("Army cap",     cur.ArmyCapBonus, nxt.ArmyCapBonus, hasNext, true,  "",   y);
            y = AddIntStatRow("Upkeep food",  cur.UpkeepFood,   nxt.UpkeepFood,   hasNext, false, "/t", y);
            y = AddFloatStatRow("Defence",    cur.DefenceBonus, nxt.DefenceBonus, hasNext,             y);
            y -= 8f;

            // divider
            var dv = NewPanel(_settleContent, "Div",
                V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0, y), V2(274, 2),
                new Color(0.65f,0.52f,0.20f,0.55f));
            _settleBodyGOs.Add(dv);
            y -= 12f;

            // ── Upgrade section ───────────────────────────────────────────────
            if (Settlements.IsMaxTier(tile.SettleTier))
            {
                var mx = NewTxt(_settleContent, "Max Tier", 18, FontStyle.Bold, TextAnchor.MiddleCenter,
                    V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0, y), V2(270, 28));
                mx.color = new Color(0.85f,0.78f,0.45f);
                _settleBodyGOs.Add(mx.gameObject);
                y -= 36f;
            }
            else
            {
                var nt = Settlements.Get(tile.Settle, tile.SettleTier + 1);
                var uh = NewTxt(_settleContent, $"Upgrade → {nt.DisplayName}", 17, FontStyle.Bold,
                    TextAnchor.MiddleLeft, V2(0,1), V2(0,1), V2(0,1), V2(16, y), V2(274, 24));
                uh.color = new Color(0.90f,0.84f,0.55f);
                _settleBodyGOs.Add(uh.gameObject);
                y -= 28f;

                y = AddStatLine($"Cost:  {TierCostString(nt)}", y);
                y = AddStatLine($"Time:  {Mathf.RoundToInt(nt.UpgradeSeconds)}s", y);
                y -= 6f;

                bool canUp = gm.CanUpgradeSettlement(tile);
                var upBtn = NewBtn(_settleContent, "Upgrade", 18,
                    V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0, y), V2(260, 46),
                    canUp ? new Color(0.20f,0.40f,0.20f) : new Color(0.30f,0.30f,0.30f));
                upBtn.interactable = canUp;
                var t_ = tile;
                upBtn.onClick.AddListener(() =>
                {
                    if (GameManager.Instance.CanUpgradeSettlement(t_)) GameManager.Instance.StartUpgrade(t_);
                });
                _settleBodyGOs.Add(upBtn.gameObject);
                y -= 54f;
            }

            // ── R2: internal buildings (skipped for Mine — AvailableFor empty) ──
            y = AddBuildingsSection(tile, y);

            // ── Wall card (capital only) / Abandon (non-capital) ───────────────
            if (isCapital)
            {
                y = AddWallCard(y);
            }
            else
            {
                var t_ = tile;
                var ab = NewBtn(_settleContent, "Abandon", 17,
                    V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0, y), V2(260, 42),
                    new Color(0.45f,0.20f,0.18f));
                ab.onClick.AddListener(() =>
                    ShowConfirm("Abandon this settlement?\nIts bonuses and upkeep will be removed.\nNo resources are refunded.",
                                () => GameManager.Instance.AbandonSettlement(t_)));
                _settleBodyGOs.Add(ab.gameObject);
                y -= 50f;
            }
        }

        _settleShownState = tile.SettleState;

        // Size the scroll content to its body, then clamp the panel to a sensible max height.
        float contentH = -y + 10f;
        var crt = _settleContent.GetComponent<RectTransform>();
        crt.sizeDelta = new Vector2(0f, contentH);

        float maxViewport = SETTLE_MAX_H - SETTLE_HEADER - SETTLE_BOTPAD;
        float viewportH   = Mathf.Clamp(contentH, 80f, maxViewport);
        float panelH      = SETTLE_HEADER + viewportH + SETTLE_BOTPAD;
        var rt = _settlePopup.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(310f, panelH);

        if (newTile)
        {
            var sr = _settlePopup.GetComponent<ScrollRect>();
            if (sr != null) sr.verticalNormalizedPosition = 1f;   // start at the top
        }
    }

    /// <summary>
    /// R2 — internal-buildings section. Two tap-to-collapse groups: "Upgrade" (existing buildings)
    /// and "Build" (kinds not yet present). The build-slot cap was removed, so the header shows just
    /// a count. Skipped for Mine (AvailableFor empty).
    /// </summary>
    float AddBuildingsSection(HexTile tile, float y)
    {
        var gm    = GameManager.Instance;
        var avail = BuildingCatalog.AvailableFor(tile.Settle);
        if (avail.Count == 0) return y;   // Mine — no buildings

        // divider
        var dv = NewPanel(_settleContent, "BdgDiv",
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0, y), V2(274, 2),
            new Color(0.65f,0.52f,0.20f,0.55f));
        _settleBodyGOs.Add(dv);
        y -= 12f;

        // Section title — just a count (slot cap removed).
        var hdr = NewTxt(_settleContent, $"Buildings  ({UINum.Fmt(tile.BuildingCount)})", 17,
            FontStyle.Bold, TextAnchor.MiddleLeft, V2(0,1), V2(0,1), V2(0,1), V2(16, y), V2(274, 24));
        hdr.color = new Color(0.90f,0.84f,0.55f);
        _settleBodyGOs.Add(hdr.gameObject);
        y -= 28f;

        // ── Upgrade group (existing buildings; built or under construction) ───
        if (tile.BuildingCount > 0)
        {
            y = AddCollapseHeader("bld_upgrade", "Upgrade", y, out bool expUp);
            if (expUp)
                foreach (var b in tile.Buildings)
                {
                    var d = BuildingCatalog.Get(b.Kind, b.Level);

                    if (b.State == SlotState.UnderConstruction)
                    {
                        y = AddStatLine($"{d.DisplayName} L{b.Level}  —  building {Mathf.CeilToInt(b.TimeRemaining)}s", y,
                                        new Color(0.82f,0.78f,0.55f));
                        continue;
                    }

                    y = AddStatLine($"{d.DisplayName} L{b.Level}  —  {d.ShortTag}", y,
                                    new Color(0.82f,0.86f,0.72f));

                    int max  = BuildingCatalog.MaxLevel(b.Kind);
                    int next = b.Level + 1;
                    if (next > max)
                    {
                        y = AddStatLine("Max", y, new Color(0.70f,0.66f,0.42f));
                        y -= 2f;
                    }
                    else if (next > tile.SettleTier)
                    {
                        // Prerequisite (R2): building level ≤ settlement tier.
                        var rb = NewBtn(_settleContent, $"Requires tier {next}", 13,
                            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0, y), V2(220, 28),
                            new Color(0.30f,0.30f,0.30f));
                        rb.interactable = false;
                        _settleBodyGOs.Add(rb.gameObject);
                        y -= 34f;
                    }
                    else
                    {
                        var nd    = BuildingCatalog.Get(b.Kind, next);
                        bool canU = gm.CanUpgradeBuilding(tile, b.Kind);
                        var ub = NewBtn(_settleContent, $"Upgrade → L{next}   {BuildCostString(nd)}", 13,
                            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0, y), V2(248, 30),
                            canU ? new Color(0.20f,0.40f,0.20f) : new Color(0.30f,0.30f,0.30f));
                        ub.interactable = canU;
                        var t_ = tile; var k_ = b.Kind;
                        ub.onClick.AddListener(() =>
                        {
                            if (GameManager.Instance.CanUpgradeBuilding(t_, k_))
                                GameManager.Instance.StartUpgradeBuilding(t_, k_);
                        });
                        _settleBodyGOs.Add(ub.gameObject);
                        y -= 36f;
                    }
                }
        }

        // ── Build group (kinds not yet present) ──────────────────────────────
        bool anyToAdd = false;
        for (int i = 0; i < avail.Count; i++)
            if (tile.GetBuilding(avail[i]) == null) { anyToAdd = true; break; }

        if (anyToAdd)
        {
            y = AddCollapseHeader("bld_build", "Build", y, out bool expBuild);
            if (expBuild)
                for (int i = 0; i < avail.Count; i++)
                {
                    var kind = avail[i];
                    if (tile.GetBuilding(kind) != null) continue;
                    var d = BuildingCatalog.Get(kind, 1);

                    y = AddStatLine($"{d.DisplayName}  ·  {BuildCostString(d)}  ·  {Mathf.RoundToInt(d.BuildSeconds)}s", y,
                                    new Color(0.80f,0.82f,0.70f));

                    bool canB = gm.CanBuildBuilding(tile, kind);
                    var bb = NewBtn(_settleContent, $"Build {d.DisplayName}", 13,
                        V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0, y), V2(248, 30),
                        canB ? new Color(0.22f,0.34f,0.46f) : new Color(0.30f,0.30f,0.30f));
                    bb.interactable = canB;
                    var t_ = tile; var k_ = kind;
                    bb.onClick.AddListener(() =>
                    {
                        if (GameManager.Instance.CanBuildBuilding(t_, k_))
                            GameManager.Instance.StartBuilding(t_, k_);
                    });
                    _settleBodyGOs.Add(bb.gameObject);
                    y -= 38f;
                }
        }

        return y;
    }

    /// <summary>5-resource cost string for a building level (parallel to TierCostString).</summary>
    static string BuildCostString(BuildingLevelDef d)
    {
        var parts = new List<string>();
        if (d.CostFood  > 0) parts.Add($"{UINum.Fmt(d.CostFood)}F");
        if (d.CostWood  > 0) parts.Add($"{UINum.Fmt(d.CostWood)}W");
        if (d.CostStone > 0) parts.Add($"{UINum.Fmt(d.CostStone)}S");
        if (d.CostGold  > 0) parts.Add($"{UINum.Fmt(d.CostGold)}G");
        if (d.CostMana  > 0) parts.Add($"{UINum.Fmt(d.CostMana)}M");
        return parts.Count == 0 ? "Free" : string.Join("  ", parts);
    }

    /// <summary>
    /// Renders one integer stat row. Skipped entirely when the current value is zero
    /// (so each settlement's identity reads cleanly). When an upgrade is available and the
    /// next-tier value differs, shows "cur → next" so the player sees the gain.
    /// </summary>
    float AddIntStatRow(string label, int cur, int next, bool hasNext, bool plus, string suffix, float y)
    {
        if (cur == 0) return y;   // hide zero-value rows
        string p   = plus ? "+" : "";
        string txt = (hasNext && next != cur)
            ? $"{label}:  {p}{UINum.Fmt(cur)}{suffix} → {p}{UINum.Fmt(next)}{suffix}"
            : $"{label}:  {p}{UINum.Fmt(cur)}{suffix}";
        return AddStatLine(txt, y);
    }

    /// <summary>Float (Defence) variant of <see cref="AddIntStatRow"/>.</summary>
    float AddFloatStatRow(string label, float cur, float next, bool hasNext, float y)
    {
        if (cur == 0f) return y;
        string txt = (hasNext && !Mathf.Approximately(next, cur))
            ? $"{label}:  +{cur:0.00} → +{next:0.00}"
            : $"{label}:  +{cur:0.00}";
        return AddStatLine(txt, y);
    }

    float AddStatLine(string text, float y) =>
        AddStatLine(text, y, new Color(0.86f, 0.86f, 0.72f));

    float AddStatLine(string text, float y, Color col)
    {
        var t = NewTxt(_settleContent, text, 15, FontStyle.Normal, TextAnchor.MiddleLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(18, y), V2(274, 22));
        t.color = col;
        _settleBodyGOs.Add(t.gameObject);
        return y - 24f;
    }

    /// <summary>
    /// Collapsible group header (caret + title). Tapping flips the collapsed state (remembered in
    /// _settleCollapse while the panel stays open) and rebuilds the scroll. Returns the next y and,
    /// via <paramref name="expanded"/>, whether the caller should render the group's items.
    /// </summary>
    float AddCollapseHeader(string key, string title, float y, out bool expanded)
    {
        bool collapsed = _settleCollapse.TryGetValue(key, out var v) && v;
        expanded = !collapsed;
        string caret = collapsed ? "▶" : "▼";   // ▶ collapsed / ▼ expanded
        var btn = NewBtn(_settleContent, $"{caret}  {title}", 15,
            V2(0,1), V2(0,1), V2(0,1), V2(14, y), V2(274, 30),
            new Color(0.16f,0.20f,0.30f));
        var lbl = btn.transform.Find("Lbl")?.GetComponent<Text>();
        if (lbl != null) { lbl.alignment = TextAnchor.MiddleLeft; lbl.color = new Color(0.90f,0.84f,0.55f); }
        string k = key; bool was = collapsed;
        btn.onClick.AddListener(() =>
        {
            _settleCollapse[k] = !was;
            if (_settleTile != null) PopulateSettlement(_settleTile);
        });
        _settleBodyGOs.Add(btn.gameObject);
        return y - 36f;
    }

    /// <summary>Builds the capital Wall card into the scroll body at <paramref name="y"/>; returns next y.</summary>
    float AddWallCard(float y)
    {
        const float CARD_H = 128f;
        var gm = GameManager.Instance;

        var card = NewPanel(_settleContent, "WallCard",
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0, y), V2(275f, CARD_H),
            new Color(0.12f,0.15f,0.22f,1f));
        AddPanelOutline(card, new Color(0.38f,0.48f,0.68f,0.65f));
        _settleBodyGOs.Add(card);

        NewTxt(card, "Wall", 18, FontStyle.Bold, TextAnchor.UpperLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(12,-8), V2(150,26));
        NewTxt(card, "Cost: 10 Stone   15 Wood", 13, FontStyle.Normal, TextAnchor.MiddleLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(12,-44), V2(255,20));

        _wallBuildBtn = NewBtn(card, "Build", 16,
            V2(0.5f,0f), V2(0.5f,0f), V2(0.5f,0f), V2(0,12), V2(150,44),
            new Color(0.18f,0.28f,0.18f));
        _wallBuildBtn.onClick.AddListener(() =>
        {
            if (GameManager.Instance.CanBuildWall()) GameManager.Instance.BuildWall();
        });

        _wallCountdownTxt = NewTxt(card, "", 26, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,0f), V2(0.5f,0f), V2(0.5f,0f), V2(0,12), V2(150,44));
        _wallCountdownTxt.color = new Color(1f,0.82f,0.18f);

        _wallBuiltTxt = NewTxt(card, "Built", 17, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,0f), V2(0.5f,0f), V2(0.5f,0f), V2(0,12), V2(150,44));
        _wallBuiltTxt.color = new Color(0.38f,0.85f,0.38f);

        // Initial visibility reflects the current wall state.
        var st = gm.CurrentWallState;
        _lastWallState = st;
        bool isNot   = st == GameManager.WallState.NotBuilt;
        bool isConst = st == GameManager.WallState.UnderConstruction;
        bool isBuilt = st == GameManager.WallState.Built;
        _wallBuildBtn    .gameObject.SetActive(isNot);
        _wallCountdownTxt.gameObject.SetActive(isConst);
        _wallBuiltTxt    .gameObject.SetActive(isBuilt);
        if (isNot) RefreshWallBuildButton();

        return y - (CARD_H + 8f);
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

    static string TierCostString(SettlementTier t)
    {
        var parts = new List<string>();
        if (t.CostFood  > 0) parts.Add($"{UINum.Fmt(t.CostFood)}F");
        if (t.CostWood  > 0) parts.Add($"{UINum.Fmt(t.CostWood)}W");
        if (t.CostStone > 0) parts.Add($"{UINum.Fmt(t.CostStone)}S");
        if (t.CostGold  > 0) parts.Add($"{UINum.Fmt(t.CostGold)}G");
        return parts.Count == 0 ? "Free" : string.Join("  ", parts);
    }

    /// <summary>Headline of a tier's non-zero per-tick figures, for the chooser cards.</summary>
    static string TierHeadline(SettlementTier t)
    {
        var parts = new List<string>();
        if (t.GoldIncome   != 0) parts.Add($"+{UINum.Fmt(t.GoldIncome)} Gold");
        if (t.FoodIncome   != 0) parts.Add($"+{UINum.Fmt(t.FoodIncome)} Food");
        if (t.Housing      != 0) parts.Add($"+{UINum.Fmt(t.Housing)} Housing");
        if (t.ArmyCapBonus != 0) parts.Add($"+{UINum.Fmt(t.ArmyCapBonus)} Army");
        if (t.UpkeepFood   != 0) parts.Add($"-{UINum.Fmt(t.UpkeepFood)} Food/t");
        return parts.Count == 0 ? "" : string.Join("   ", parts);
    }

    /// <summary>"Need X Wood / Y Stone" describing how short the player is of a tier's cost.</summary>
    static string CostShortfall(SettlementTier t)
    {
        var gm = GameManager.Instance;
        if (gm == null) return "";
        var parts = new List<string>();
        if (gm.Food  < t.CostFood)  parts.Add($"{UINum.Fmt(t.CostFood  - gm.Food)} Food");
        if (gm.Wood  < t.CostWood)  parts.Add($"{UINum.Fmt(t.CostWood  - gm.Wood)} Wood");
        if (gm.Stone < t.CostStone) parts.Add($"{UINum.Fmt(t.CostStone - gm.Stone)} Stone");
        if (gm.Gold  < t.CostGold)  parts.Add($"{UINum.Fmt(t.CostGold  - gm.Gold)} Gold");
        return parts.Count == 0 ? "" : "Need " + string.Join(" / ", parts);
    }

    // ── Resource / population HUD ───────────────────────────────────────────────

    // NOTE: OnResourcesChanged is still the 5-arg (food/wood/stone/gold/mana) event — Metal is NOT
    // carried by it, so we read gm.Metal here on every refresh that the event triggers each tick.
    void UpdateResourceDisplay(int f, int w, int s, int g, int m)
    {
        // Right-aligned value column; plain int formatting (no padding → no "000" artifacts).
        SetFlashText(_foodTxt,  FmtRes(_foodTxt,  f), f, ref _lastFood,  new Color(1.00f, 0.88f, 0.20f));
        SetFlashText(_woodTxt,  FmtRes(_woodTxt,  w), w, ref _lastWood,  new Color(0.38f, 0.85f, 0.38f));
        SetFlashText(_stoneTxt, FmtRes(_stoneTxt, s), s, ref _lastStone, new Color(0.75f, 0.75f, 0.82f));
        SetFlashText(_goldTxt,  FmtRes(_goldTxt,  g), g, ref _lastGold,  new Color(0.98f, 0.80f, 0.25f));
        SetFlashText(_manaTxt,  FmtRes(_manaTxt,  m), m, ref _lastMana,  new Color(0.62f, 0.55f, 1.00f));

        var gm = GameManager.Instance;
        if (gm != null)
            SetFlashText(_metalTxt, FmtRes(_metalTxt, gm.Metal), gm.Metal, ref _lastMetal,
                         new Color(0.60f, 0.70f, 0.84f));
    }

    void OnPopulationChanged(int people, int popCap, int armyCap)
    {
        UpdatePopulationDisplay(people, popCap, armyCap);
    }

    void UpdatePopulationDisplay(int people, int popCap, int armyCap)
    {
        SetFlashText(_peopleTxt, $"{FmtRes(_peopleTxt, people)}/{FmtRes(_peopleTxt, popCap)}", people, ref _lastPeople,
            new Color(0.95f, 0.78f, 0.55f));

        // R5 — Army row now shows fielded MEN / MobilizableMen (the hard 8%-of-pop cap), summed
        // across both armies. (ArmyCap is still computed but no longer the army limiter.)
        int men = 0, mobCap = 0;
        var gm = GameManager.Instance;
        if (gm != null)
        {
            var a0 = gm.GetArmy(0);
            var a1 = gm.GetArmy(1);
            if (a0 != null) men += a0.TotalMen;
            if (a1 != null) men += a1.TotalMen;
            mobCap = gm.MobilizableMen;
        }
        SetFlashText(_armyTxt, $"{FmtRes(_armyTxt, men)}/{FmtRes(_armyTxt, mobCap)}", men, ref _lastArmy,
            new Color(0.80f, 0.62f, 0.55f));

        // Starvation warning (cheap; only shown when keeps are starving).
        if (_starveTxt != null)
        {
            int sk = gm != null ? gm.StarvingKeeps : 0;
            bool show = sk > 0;
            _starveTxt.gameObject.SetActive(show);
            if (show) _starveTxt.text = $"⚠ {sk} keep{(sk > 1 ? "s" : "")} starving";
        }
    }

    // Per-cell number format: tapped cells show the raw thousands-comma number
    // ("1,250,000"); untapped cells use the abbreviated form ("1.2m").
    string FmtRes(Text txt, long n) =>
        (txt != null && _resFull.Contains(txt)) ? n.ToString("#,0") : UINum.Fmt(n);

    // Toggle a HUD value label between full and abbreviated, then redraw the HUD.
    void ToggleResFull(Text txt)
    {
        if (txt == null) return;
        if (!_resFull.Add(txt)) _resFull.Remove(txt);   // Add returns false if already present
        RefreshResourceHUD();
    }

    // Re-render the resource + population rows with current values (no flash, since
    // values are unchanged) so a format toggle shows immediately.
    void RefreshResourceHUD()
    {
        var gm = GameManager.Instance;
        if (gm == null) return;
        UpdateResourceDisplay(gm.Food, gm.Wood, gm.Stone, gm.Gold, gm.Mana);
        UpdatePopulationDisplay(gm.People, gm.PopCap, gm.ArmyCap);
    }

    void SetFlashText(Text txt, string full, int val, ref int last, Color baseCol)
    {
        if (txt == null) return;
        txt.text = full;
        bool first = last == int.MinValue;
        if (!first && val != last)
            StartCoroutine(FlashText(txt, val > last ? new Color(0.45f, 1f, 0.45f) : new Color(1f, 0.5f, 0.4f), baseCol));
        else if (first)
            txt.color = baseCol;
        last = val;
    }

    IEnumerator FlashText(Text txt, Color flash, Color baseCol)
    {
        var rt = txt.rectTransform;
        float t = 0f; const float dur = 0.38f;
        while (t < dur && txt != null)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / dur);
            txt.color = Color.Lerp(flash, baseCol, k);
            float s = 1f + 0.18f * (1f - k) * Mathf.Sin(k * Mathf.PI);   // brief punch
            rt.localScale = new Vector3(s, s, 1f);
            yield return null;
        }
        if (txt != null) { txt.color = baseCol; rt.localScale = Vector3.one; }
    }

    // ── Shared popup entrance: fade + slight scale-up (no text squish) ───────────
    void PopIn(GameObject go, float dur = 0.15f, float fromScale = 0.92f)
    {
        if (go == null) return;
        go.SetActive(true);
        var cg = go.GetComponent<CanvasGroup>();
        if (cg == null) cg = go.AddComponent<CanvasGroup>();
        StartCoroutine(PopInRoutine(go.GetComponent<RectTransform>(), cg, dur, fromScale));
    }

    IEnumerator PopInRoutine(RectTransform rt, CanvasGroup cg, float dur, float fromScale)
    {
        float t = 0f;
        while (t < dur && cg != null)
        {
            t += Time.deltaTime;
            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / dur));
            cg.alpha      = k;
            float s       = Mathf.Lerp(fromScale, 1f, k);
            rt.localScale = new Vector3(s, s, 1f);
            yield return null;
        }
        if (cg != null) cg.alpha = 1f;
        if (rt != null) rt.localScale = Vector3.one;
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
        // Reflect the now-active army's camp state on the Camp/Dismantle button.
        // Armies don't exist until the capital is founded — guard against a null army.
        if (_campBtnIcon != null && GameManager.Instance != null)
        {
            var army = GameManager.Instance.GetArmy(activeIdx);
            if (army != null) _campBtnIcon.sprite = army.IsCamped ? _icnDismantle : _icnCamp;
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
            // New start-flow: no armies/capital yet. Prompt the player to pick a capital site;
            // the army HUD + action bar are revealed only after the capital is founded.
            if (!GameManager.Instance.CapitalFounded) ShowCapitalPrompt();
        });
    }

    // ── Resource window (TOP-RIGHT; 4 columns × 2 rows) ──────────────────────────
    // Cols 0-2 hold the six resources (Food/Wood, Stone/Gold, Mana/Metal); col 3 holds the
    // Population / Army readout next to them. Anchored top-right and sized so a formatted value
    // like "1.2m" never collides with the next column or runs off the screen edge.
    void BuildResourceWindow()
    {
        BuildResourceIcons();

        var foodCol   = new Color(1.0f, 0.88f, 0.20f);
        var woodCol   = new Color(0.38f, 0.85f, 0.38f);
        var stoneCol  = new Color(0.75f, 0.75f, 0.82f);
        var goldCol   = new Color(0.98f, 0.80f, 0.25f);   // money currency
        var manaCol   = new Color(0.62f, 0.55f, 1.0f);    // magic pool
        var metalCol  = new Color(0.60f, 0.70f, 0.84f);   // R6 — steel / grey-blue
        var peopleCol = new Color(0.95f, 0.78f, 0.55f);
        var armyCol   = new Color(0.80f, 0.62f, 0.55f);

        // 3 resource columns (icon + value) + a wider 4th column for People/Army "n/cap" strings.
        const float pad = 10f, cellW = 100f, col3W = 172f, cellH = 36f;
        const float panelW  = pad + 3f * cellW + col3W + pad;   // 10 + 300 + 172 + 10 = 492
        const float gridTop = -pad;

        float starveY = gridTop - 2f * cellH - 4f;             // warning row under the grid
        const float panelH = pad + 2f * cellH + 4f + 24f + pad;

        // Anchor TOP-RIGHT (pivot top-right), pinned 14px in from the right/top edges.
        var panel = NewPanel(_canvas.gameObject, "ResWindow",
            V2(1,1), V2(1,1), V2(1,1),
            V2(-14,-14), V2(panelW, panelH), new Color(0.06f,0.09f,0.16f,0.90f));
        AddPanelOutline(panel, new Color(0.30f,0.42f,0.62f));

        // Column x's (children anchor to the panel's top-left regardless of the panel's pivot).
        float c0 = pad, c1 = pad + cellW, c2 = pad + 2f * cellW, c3 = pad + 3f * cellW;
        float r0 = gridTop, r1 = gridTop - cellH;

        _foodTxt  = ResCell(panel, _rIcnFood,  foodCol,  c0, r0, cellW, cellH, 19);
        _woodTxt  = ResCell(panel, _rIcnWood,  woodCol,  c0, r1, cellW, cellH, 19);
        _stoneTxt = ResCell(panel, _rIcnStone, stoneCol, c1, r0, cellW, cellH, 19);
        _goldTxt  = ResCell(panel, _rIcnGold,  goldCol,  c1, r1, cellW, cellH, 19);
        _manaTxt  = ResCell(panel, _rIcnMana,  manaCol,  c2, r0, cellW, cellH, 19);
        _metalTxt = ResCell(panel, _rIcnMetal, metalCol, c2, r1, cellW, cellH, 19);

        // 4th column: Population (top) / Army men (bottom), beside the resources.
        _peopleTxt = ResCell(panel, _rIcnPeople, peopleCol, c3, r0, col3W, cellH, 18);
        _armyTxt   = ResCell(panel, _rIcnArmy,   armyCol,   c3, r1, col3W, cellH, 18);

        // Starvation warning (light touch; hidden unless any keep is starving).
        _starveTxt = NewTxt(panel, "", 15, FontStyle.Bold, TextAnchor.MiddleLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(pad, starveY), V2(panelW - 2f*pad, 24));
        _starveTxt.color = new Color(0.95f, 0.35f, 0.30f);
        _starveTxt.gameObject.SetActive(false);
    }

    /// <summary>One HUD cell: a tinted icon on the left + a value Text on the right; returns the value Text.</summary>
    Text ResCell(GameObject panel, Sprite icon, Color col, float x, float yTop,
                 float cellW, float cellH, int fs)
    {
        float iconSize = Mathf.Min(cellH - 8f, 26f);
        var igo = new GameObject("ResIcon");
        igo.transform.SetParent(panel.transform, false);
        Rt(igo, V2(0,1), V2(0,1), V2(0,1),
           V2(x, yTop - (cellH - iconSize) * 0.5f), V2(iconSize, iconSize));
        var img = igo.AddComponent<Image>();
        img.sprite = icon; img.preserveAspect = true; img.color = col;

        float vx = x + iconSize + 6f;
        var val = NewTxt(panel, "0", fs, FontStyle.Bold, TextAnchor.MiddleLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(vx, yTop), V2(cellW - iconSize - 10f, cellH));
        val.color = col;
        // Let long formatted values (e.g. "999.9k") extend within their column instead of
        // wrapping/clipping in the value box; the cell pitch leaves room before the next column.
        val.horizontalOverflow = HorizontalWrapMode.Overflow;
        val.verticalOverflow   = VerticalWrapMode.Truncate;

        // Tapping the value toggles full ("1,250,000") vs abbreviated ("1.2m") display.
        // Transition.None so the Button never tints/overrides our color + flash logic;
        // the value Text is the raycast target (its 64×36 box, clear of the icons).
        var btn = val.gameObject.AddComponent<Button>();
        btn.transition    = Selectable.Transition.None;
        btn.targetGraphic = val;
        Text cell = val;
        btn.onClick.AddListener(() => ToggleResFull(cell));

        return val;
    }

    void BuildResourceIcons()
    {
        _rIcnFood   = MakeIcon(DrawTri);     // up-triangle (grain)
        _rIcnWood   = MakeIcon(DrawLog);     // horizontal log
        _rIcnStone  = MakeIcon(DrawSquare);  // square block
        _rIcnGold   = MakeIcon(DrawCoin);    // coin disc
        _rIcnMana   = MakeIcon(DrawGem);     // diamond
        _rIcnPeople = MakeIcon(DrawPerson);  // figure
        _rIcnArmy   = MakeIcon(DrawSword);   // sword
        _rIcnMetal  = MakeIcon(DrawIngot);   // R6 — metal ingot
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

        _terrTitle = NewTxt(panel, "Region", 22, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-40), V2(240,32));

        NewImg(panel, V2(0,1), V2(0,1), V2(0,1), V2(12,-76), V2(251,2),
               new Color(0.30f,0.44f,0.65f,0.55f));

        _terrInfo = NewTxt(panel, "", 19, FontStyle.Normal, TextAnchor.MiddleCenter,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-108), V2(240,28));
        _terrInfo.color = new Color(0.88f,0.88f,0.72f);
    }

    // ── Settlement chooser popup (Town / Keep) ───────────────────────────────────
    void BuildChooserPopup()
    {
        var panel = NewPanel(_canvas.gameObject, "SettleChooser",
            V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f),
            V2(0,0), V2(340,360), new Color(0.08f,0.10f,0.17f,0.97f));
        AddPanelOutline(panel, new Color(0.55f,0.58f,0.88f));
        _chooserPopup = panel;

        var x = NewBtn(panel, "X", 18,
            V2(0,1), V2(0,1), V2(0,1), V2(10,-10), V2(30,30), new Color(0.40f,0.10f,0.10f));
        x.onClick.AddListener(() => { panel.SetActive(false); GameManager.Instance.ClearSelection(); });

        NewTxt(panel, "Build Settlement", 22, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-38), V2(300,30));

        NewImg(panel, V2(0,1), V2(0,1), V2(0,1), V2(14,-70), V2(312,2),
               new Color(0.55f,0.58f,0.88f,0.55f));
    }

    // ── Settlement / upgrade scroll ───────────────────────────────────────────────
    // Static shell; the body (stats / upgrade / wall / abandon) is rebuilt dynamically
    // by PopulateSettlement() each time a settlement is selected or its state changes.
    void BuildSettlementPopup()
    {
        var panel = NewPanel(_canvas.gameObject, "SettlementScroll",
            V2(0,0.5f), V2(0,0.5f), V2(0,0.5f),
            V2(18,0), V2(310,480), new Color(0.08f,0.10f,0.17f,0.96f));
        AddPanelOutline(panel, new Color(0.65f,0.52f,0.20f));
        _settlePopup = panel;

        var x = NewBtn(panel, "X", 18,
            V2(0,1), V2(0,1), V2(0,1), V2(10,-10), V2(30,30),
            new Color(0.40f,0.10f,0.10f));
        x.onClick.AddListener(() => { panel.SetActive(false); GameManager.Instance.ClearSelection(); });

        _settleTitle = NewTxt(panel, "Settlement", 24, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-40), V2(260,34));

        _settleSubtitle = NewTxt(panel, "", 16, FontStyle.Normal, TextAnchor.MiddleCenter,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-72), V2(260,24));
        _settleSubtitle.color = new Color(0.82f,0.78f,0.62f);

        NewImg(panel, V2(0,1), V2(0,1), V2(0,1), V2(12,-94), V2(286,2),
               new Color(0.65f,0.52f,0.20f,0.55f));

        // Scrollable body below the header — keeps the panel a sensible size when stats +
        // buildings overflow. Body items are parented to the returned content object.
        _settleContent = MakeScroll(panel, SETTLE_HEADER, SETTLE_BOTPAD, 8f);
    }

    const float SETTLE_HEADER = 100f;   // title + subtitle + divider region (kept fixed, above the scroll)
    const float SETTLE_BOTPAD = 12f;
    const float SETTLE_MAX_H  = 600f;   // clamp so the scroll fits the screen with margins

    /// <summary>
    /// Adds a vertical ScrollRect to <paramref name="panel"/> occupying everything below
    /// <paramref name="topInset"/> px (the fixed header). Returns the Content GameObject;
    /// set its RectTransform height after filling it, and the mask clips the overflow.
    /// </summary>
    GameObject MakeScroll(GameObject panel, float topInset, float botInset, float sidePad,
                          float scrollSens = 30f)
    {
        var vpGO = new GameObject("Viewport");
        vpGO.transform.SetParent(panel.transform, false);
        var vp = vpGO.AddComponent<RectTransform>();
        vp.anchorMin = new Vector2(0,0); vp.anchorMax = new Vector2(1,1); vp.pivot = new Vector2(0.5f,1f);
        vp.offsetMin = new Vector2(sidePad, botInset);
        vp.offsetMax = new Vector2(-sidePad, -topInset);
        vpGO.AddComponent<RectMask2D>();

        var cGO = new GameObject("Content");
        cGO.transform.SetParent(vpGO.transform, false);
        var c = cGO.AddComponent<RectTransform>();
        c.anchorMin = new Vector2(0,1); c.anchorMax = new Vector2(1,1); c.pivot = new Vector2(0.5f,1f);
        c.anchoredPosition = Vector2.zero; c.sizeDelta = new Vector2(0, 10f);

        var sr = panel.AddComponent<ScrollRect>();
        sr.viewport = vp; sr.content = c;
        sr.horizontal = false; sr.vertical = true;
        sr.movementType = ScrollRect.MovementType.Clamped;
        sr.scrollSensitivity = scrollSens;
        return cGO;
    }

    // ── Army HUD (bottom-centre) ───────────────────────────────────────────────
    void BuildArmyHUD()
    {
        var panel = NewPanel(_canvas.gameObject, "ArmyHUD",
            V2(0.5f,0f), V2(0.5f,0f), V2(0.5f,0f),
            V2(0,14), V2(310,68), new Color(0.05f,0.07f,0.13f,0.88f));
        AddPanelOutline(panel, new Color(0.30f,0.38f,0.55f));
        _armyHUD = panel;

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

        // R4 — "Recruit" opens the army-management menu (sits above the HUD).
        var mb = NewBtn(panel, "Recruit", 16,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,34), V2(160,30),
            new Color(0.20f,0.34f,0.50f));
        AddPanelOutline(mb.gameObject, new Color(0.40f,0.55f,0.80f));
        mb.onClick.AddListener(ToggleArmyMenu);
    }

    // ════════════════════════════════════════════════════════════════════════════
    // R4 — Army-management menu (recruit + disband)
    // ════════════════════════════════════════════════════════════════════════════

    void BuildArmyMenu()
    {
        var panel = NewPanel(_canvas.gameObject, "ArmyMenu",
            V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f),
            V2(0,0), V2(620,560), new Color(0.07f,0.10f,0.17f,0.97f));
        AddPanelOutline(panel, new Color(0.40f,0.55f,0.80f));
        _armyMenu = panel;

        var x = NewBtn(panel, "X", 18,
            V2(0,1), V2(0,1), V2(0,1), V2(10,-10), V2(30,30), new Color(0.40f,0.10f,0.10f));
        x.onClick.AddListener(() => _armyMenu.SetActive(false));

        NewTxt(panel, "Army Management", 24, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-30), V2(560,32));

        _armyMenuReadout = NewTxt(panel, "", 17, FontStyle.Normal, TextAnchor.MiddleCenter,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-62), V2(560,26));
        _armyMenuReadout.color = new Color(0.85f,0.85f,0.66f);

        // Army target toggle
        NewTxt(panel, "Into army:", 16, FontStyle.Normal, TextAnchor.MiddleRight,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(-150,-92), V2(120,26));
        for (int i = 0; i < 2; i++)
        {
            int idx = i;
            _menuArmyBtns[i] = NewBtn(panel, "Army " + (i + 1), 15,
                V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f),
                V2(-10 + i * 100, -92), V2(92,28), ArmyDimColors[i]);
            _menuArmyBtns[i].onClick.AddListener(() => { _menuArmyIdx = idx; PopulateArmyMenu(); });
        }

        NewImg(panel, V2(0,1), V2(0,1), V2(0,1), V2(14,-116), V2(592,2),
               new Color(0.40f,0.55f,0.80f,0.5f));

        // Column headers
        NewTxt(panel, "Raise from (dbl-click → focus):", 15, FontStyle.Bold, TextAnchor.MiddleLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(16,-124), V2(250,24)).color = new Color(0.78f,0.86f,0.98f);
        NewTxt(panel, "Train (men)", 15, FontStyle.Bold, TextAnchor.MiddleLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(290,-124), V2(300,24)).color = new Color(0.78f,0.86f,0.98f);

        // Scrollable body region between the column headers and the bottom action row.
        _armyMenuContent = MakeScroll(panel, 150f, 60f, 8f);

        // Bottom action row (added after the scroll so it stays on top).
        // Train — commits every slider's chosen men via RecruitMen, then resets the sliders.
        var trainBtn = NewBtn(panel, "Train", 18,
            V2(0.5f,0f), V2(0.5f,0f), V2(0.5f,0f), V2(-120,16), V2(220,40),
            new Color(0.20f,0.42f,0.22f));
        AddPanelOutline(trainBtn.gameObject, new Color(0.40f,0.70f,0.42f));
        trainBtn.onClick.AddListener(CommitTraining);

        // Small Disband-evenly control kept alongside Train.
        var de = NewBtn(panel, "Disband Evenly (1)", 14,
            V2(0.5f,0f), V2(0.5f,0f), V2(0.5f,0f), V2(140,16), V2(190,34),
            new Color(0.45f,0.22f,0.20f));
        de.onClick.AddListener(() => { GameManager.Instance.DisbandEven(1); });
    }

    void ToggleArmyMenu()
    {
        if (_armyMenu == null) return;
        if (_armyMenu.activeSelf) { _armyMenu.SetActive(false); return; }
        _menuArmyIdx = GameManager.Instance.ActiveArmyIndex;
        var pts = GameManager.Instance.RaisePoints();
        if (_raisePoint == null || !pts.Contains(_raisePoint))
            _raisePoint = pts.Count > 0 ? pts[0] : null;
        PopulateArmyMenu();
        PopIn(_armyMenu);
    }

    void OnArmiesChanged()
    {
        if (_armyMenu != null && _armyMenu.activeSelf) PopulateArmyMenu();
        UpdatePopulationDisplay(GameManager.Instance.People, GameManager.Instance.PopCap,
                                GameManager.Instance.ArmyCap);
        RefreshArmyHUDVisibility();   // army may have gained/lost its last men
    }

    void PopulateArmyMenu()
    {
        foreach (var go in _armyMenuBodyGOs) if (go != null) Destroy(go);
        _armyMenuBodyGOs.Clear();
        _recruitSliders.Clear();
        _recruitCountTxts.Clear();
        _capBarFill = null; _capBarTxt = null;

        var gm = GameManager.Instance;
        if (gm == null) return;

        // Highlight the active army-target toggle.
        for (int i = 0; i < 2; i++)
        {
            if (_menuArmyBtns[i] == null) continue;
            var c = (i == _menuArmyIdx) ? ArmyActiveColors[i] : ArmyDimColors[i];
            var img = _menuArmyBtns[i].GetComponent<Image>(); if (img != null) img.color = c;
            var cb = _menuArmyBtns[i].colors; cb.normalColor = c;
            cb.highlightedColor = Color.Lerp(c, Color.white, 0.25f);
            _menuArmyBtns[i].colors = cb;
        }

        // R5 — readout shows fielded MEN vs the hard 8% MobilizableMen cap, this army's regiments
        // vs unlocked slots, and the separate mage gate (Mana/MagePop still apply on top).
        var menuArmy = gm.GetArmy(_menuArmyIdx);
        int armyMen  = menuArmy != null ? menuArmy.TotalMen : 0;
        int regs     = menuArmy != null ? menuArmy.RegimentCount : 0;
        _armyMenuReadout.text =
            $"Men {UINum.Fmt(armyMen)} / {UINum.Fmt(gm.MobilizableMen)} mobilizable" +
            $"   Regiments {regs} / {gm.RegimentSlots}     " +
            $"Mages {UINum.Fmt(gm.MagePopUsed)} / {UINum.Fmt(gm.MagePop)}";

        // Settlement list (left column) — content-relative coords now (scroll handles overflow).
        var pts = gm.RaisePoints();
        float y = -8f;
        if (pts.Count == 0)
        {
            var t = NewTxt(_armyMenuContent, "No Barracks settlement.\nBuild a Barracks first.", 14,
                FontStyle.Italic, TextAnchor.UpperLeft,
                V2(0,1), V2(0,1), V2(0,1), V2(16,y), V2(255,60));
            t.color = new Color(0.85f,0.6f,0.55f);
            _armyMenuBodyGOs.Add(t.gameObject);
            y -= 64f;
        }
        foreach (var s in pts)
        {
            var settle = s;
            bool sel = (s == _raisePoint);
            string label = $"{s.Settle} {s.SettleTier}  (pop {UINum.Fmt(s.SettlePopulation)})";
            var b = NewBtn(_armyMenuContent, label, 14,
                V2(0,1), V2(0,1), V2(0,1), V2(16,y), V2(255,30),
                sel ? new Color(0.22f,0.40f,0.30f) : new Color(0.16f,0.20f,0.28f));
            b.onClick.AddListener(() => OnRaisePointClicked(settle));
            _armyMenuBodyGOs.Add(b.gameObject);
            y -= 34f;
        }

        // ── Recruit trainer (right column): capacity bar + one slider per unit type ──
        // The settlement charged is chosen internally by RecruitMen (most-populous Barracks); we
        // mirror that here so CanRecruit / affordability gating matches what Train will actually do.
        HexTile best = null; int bestPop = -1;
        foreach (var s in pts) if (s.SettlePopulation > bestPop) { bestPop = s.SettlePopulation; best = s; }

        int headroom = Mathf.Max(0, gm.MobilizableMen - gm.TotalMenOwned());

        const float colX = 290f, colW = 300f;
        float ry = -8f;

        // Capacity bar — allocated/used men vs the hard 8% MobilizableMen cap.
        const float capH = 24f;
        var capBg = NewPanel(_armyMenuContent, "CapBar",
            V2(0,1), V2(0,1), V2(0,1), V2(colX, ry), V2(colW, capH),
            new Color(0.10f,0.13f,0.20f,1f));
        AddPanelOutline(capBg, new Color(0.40f,0.55f,0.80f,0.6f));
        _armyMenuBodyGOs.Add(capBg);

        var fillGO = new GameObject("CapFill");
        fillGO.transform.SetParent(capBg.transform, false);
        var fillRt = fillGO.AddComponent<RectTransform>();
        fillRt.anchorMin = new Vector2(0,0); fillRt.anchorMax = new Vector2(0,1);
        fillRt.pivot = new Vector2(0,0.5f);
        fillRt.anchoredPosition = new Vector2(2f,0f);
        fillRt.sizeDelta = new Vector2(0f, -4f);   // full height minus 2px top/bottom inset
        _capBarFill = fillGO.AddComponent<Image>();
        _capBarFill.color = new Color(0.30f,0.55f,0.85f,0.95f);
        _capBarFullW = colW - 4f;

        _capBarTxt = NewTxt(capBg, "", 13, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0,0), V2(colW-8f, 20f));
        _capBarTxt.color = new Color(0.92f,0.94f,0.82f);

        ry -= capH + 12f;

        var sliderFill = new Color(0.32f,0.56f,0.84f,0.95f);
        foreach (var type in AllUnitTypes)
        {
            var cost = GameManager.CostOf(type);
            string reason = "needs Barracks";
            bool canAny = best != null && gm.CanRecruit(best, type, _menuArmyIdx, out reason);

            // Per-type ceiling: headroom ∩ resource affordability (∩ mage pool for mages).
            int afford  = AffordableMenUI(cost);
            int typeMax = Mathf.Max(0, Mathf.Min(headroom, afford));
            if (type == UnitData.UnitType.Mage)
                typeMax = Mathf.Min(typeMax, Mathf.Max(0, gm.MagePop - gm.MagePopUsed));
            bool enabled = canAny && typeMax > 0;

            // Header: type name + per-man cost, with a live chosen-men count on the right.
            var hd = NewTxt(_armyMenuContent, $"{type}    {CostStr(cost)}", 14, FontStyle.Bold,
                TextAnchor.MiddleLeft, V2(0,1), V2(0,1), V2(0,1), V2(colX, ry), V2(colW-60f, 20f));
            hd.color = enabled ? new Color(0.92f,0.92f,0.80f) : new Color(0.60f,0.60f,0.62f);
            _armyMenuBodyGOs.Add(hd.gameObject);

            var ct = NewTxt(_armyMenuContent, "0", 14, FontStyle.Bold, TextAnchor.MiddleRight,
                V2(0,1), V2(0,1), V2(0,1), V2(colX + colW - 58f, ry), V2(56f, 20f));
            ct.color = new Color(0.85f,0.90f,0.70f);
            _armyMenuBodyGOs.Add(ct.gameObject);
            _recruitCountTxts[type] = ct;
            ry -= 24f;

            // Slider (large handle for touch). Max≥1 always (uGUI needs max>min); disabled if !enabled.
            var captured = type;
            var sl = MakeSlider(_armyMenuContent, V2(0,1), V2(0,1), V2(colX, ry), V2(colW, 32f),
                                0f, Mathf.Max(1f, typeMax), sliderFill,
                                _ => OnRecruitSliderChanged(captured));
            sl.interactable = enabled;
            _recruitSliders[type] = sl;
            _armyMenuBodyGOs.Add(sl.gameObject);
            ry -= 38f;

            if (!enabled && !string.IsNullOrEmpty(reason))
            {
                var rs = NewTxt(_armyMenuContent, reason, 12, FontStyle.Italic, TextAnchor.MiddleLeft,
                    V2(0,1), V2(0,1), V2(0,1), V2(colX, ry+4f), V2(colW, 16f));
                rs.color = new Color(0.85f,0.55f,0.50f);
                _armyMenuBodyGOs.Add(rs.gameObject);
                ry -= 16f;
            }
            ry -= 8f;
        }

        // Initialise the capacity bar to the current fielded/cap state (sliders start at 0).
        UpdateRecruitCounts(0);

        // Size scroll content to the taller of the two columns.
        if (_armyMenuContent != null)
        {
            float used = Mathf.Max(-y, -ry) + 10f;
            var crt = _armyMenuContent.GetComponent<RectTransform>();
            crt.sizeDelta = new Vector2(0f, Mathf.Max(used, 10f));
        }
    }

    // ── Slider trainer helpers ───────────────────────────────────────────────────

    /// <summary>Resource-only affordability (men) for a recruit cost; mirrors GameManager.AffordableMen
    /// (which is private). Cross-type resource contention is resolved by RecruitMen at commit time.</summary>
    int AffordableMenUI(GameManager.RecruitCost c)
    {
        var gm = GameManager.Instance;
        if (gm == null) return 0;
        int m = int.MaxValue;
        if (c.Food  > 0) m = Mathf.Min(m, gm.Food  / c.Food);
        if (c.Wood  > 0) m = Mathf.Min(m, gm.Wood  / c.Wood);
        if (c.Stone > 0) m = Mathf.Min(m, gm.Stone / c.Stone);
        if (c.Gold  > 0) m = Mathf.Min(m, gm.Gold  / c.Gold);
        if (c.Mana  > 0) m = Mathf.Min(m, gm.Mana  / c.Mana);
        return m == int.MaxValue ? 0 : m;
    }

    /// <summary>A slider moved: clamp the total allocation across all sliders to the men headroom
    /// (can never exceed MobilizableMen) and refresh the counts + capacity bar.</summary>
    void OnRecruitSliderChanged(UnitData.UnitType moved)
    {
        if (_recruitSliderGuard) return;
        var gm = GameManager.Instance;
        if (gm == null) return;

        int headroom = Mathf.Max(0, gm.MobilizableMen - gm.TotalMenOwned());
        int sum = 0;
        foreach (var kv in _recruitSliders) sum += Mathf.RoundToInt(kv.Value.value);

        if (sum > headroom && _recruitSliders.TryGetValue(moved, out var s))
        {
            int overflow = sum - headroom;
            _recruitSliderGuard = true;
            s.value = Mathf.Max(0, Mathf.RoundToInt(s.value) - overflow);
            _recruitSliderGuard = false;
            sum = 0;
            foreach (var kv in _recruitSliders) sum += Mathf.RoundToInt(kv.Value.value);
        }
        UpdateRecruitCounts(sum);
    }

    /// <summary>Refreshes each slider's chosen-men label and fills the capacity bar to
    /// (fielded + allocated) / MobilizableMen.</summary>
    void UpdateRecruitCounts(int sum)
    {
        var gm = GameManager.Instance;
        if (gm == null) return;

        foreach (var kv in _recruitSliders)
            if (_recruitCountTxts.TryGetValue(kv.Key, out var ct))
                ct.text = UINum.Fmt(Mathf.RoundToInt(kv.Value.value));

        int cap     = gm.MobilizableMen;
        int fielded = gm.TotalMenOwned();
        int used    = Mathf.Min(cap, fielded + sum);
        float frac  = cap > 0 ? (float)used / cap : 0f;

        if (_capBarFill != null)
        {
            var rt = _capBarFill.rectTransform;
            rt.sizeDelta = new Vector2(_capBarFullW * Mathf.Clamp01(frac), rt.sizeDelta.y);
        }
        if (_capBarTxt != null)
            _capBarTxt.text = $"Allocated {UINum.Fmt(sum)}   ·   {UINum.Fmt(used)} / {UINum.Fmt(cap)} men";
    }

    /// <summary>Train button: commit every slider's chosen men via RecruitMen, then rebuild
    /// (which resets the sliders to 0). Values are snapshotted first so the rebuild RecruitMen
    /// triggers (via OnArmiesChanged) doesn't mutate the dictionary we're iterating.</summary>
    void CommitTraining()
    {
        var gm = GameManager.Instance;
        if (gm == null) return;

        var orders = new List<KeyValuePair<UnitData.UnitType,int>>();
        foreach (var kv in _recruitSliders)
        {
            int men = Mathf.RoundToInt(kv.Value.value);
            if (men > 0) orders.Add(new KeyValuePair<UnitData.UnitType,int>(kv.Key, men));
        }
        foreach (var o in orders) gm.RecruitMen(_menuArmyIdx, o.Key, o.Value);

        PopulateArmyMenu();   // rebuild → sliders reset to 0, bar reflects new fielded men
    }

    /// <summary>Builds a uGUI Slider (background trough + fill + large draggable handle).</summary>
    Slider MakeSlider(GameObject parent, Vector2 anc, Vector2 pivot, Vector2 pos, Vector2 size,
                      float min, float max, Color fillCol,
                      UnityEngine.Events.UnityAction<float> onChange)
    {
        var go = new GameObject("Slider");
        go.transform.SetParent(parent.transform, false);
        Rt(go, anc, anc, pivot, pos, size);
        var slider = go.AddComponent<Slider>();

        float hpad = size.y * 0.5f;   // handle half-width inset

        // Background trough
        var bg = new GameObject("BG"); bg.transform.SetParent(go.transform, false);
        var bgrt = bg.AddComponent<RectTransform>();
        bgrt.anchorMin = new Vector2(0,0.28f); bgrt.anchorMax = new Vector2(1,0.72f);
        bgrt.offsetMin = Vector2.zero; bgrt.offsetMax = Vector2.zero;
        bg.AddComponent<Image>().color = new Color(0.10f,0.13f,0.20f,1f);

        // Fill area + fill (slider drives fill's anchorMax.x by value)
        var fa = new GameObject("Fill Area"); fa.transform.SetParent(go.transform, false);
        var fart = fa.AddComponent<RectTransform>();
        fart.anchorMin = new Vector2(0,0.28f); fart.anchorMax = new Vector2(1,0.72f);
        fart.offsetMin = new Vector2(hpad,0); fart.offsetMax = new Vector2(-hpad,0);
        var fillGO = new GameObject("Fill"); fillGO.transform.SetParent(fa.transform, false);
        var fillrt = fillGO.AddComponent<RectTransform>();
        fillrt.anchorMin = new Vector2(0,0); fillrt.anchorMax = new Vector2(1,1);
        fillrt.offsetMin = Vector2.zero; fillrt.offsetMax = Vector2.zero; fillrt.sizeDelta = Vector2.zero;
        fillGO.AddComponent<Image>().color = fillCol;

        // Handle slide area + handle (large, touch-friendly)
        var ha = new GameObject("Handle Slide Area"); ha.transform.SetParent(go.transform, false);
        var hart = ha.AddComponent<RectTransform>();
        hart.anchorMin = new Vector2(0,0); hart.anchorMax = new Vector2(1,1);
        hart.offsetMin = new Vector2(hpad,0); hart.offsetMax = new Vector2(-hpad,0);
        var handle = new GameObject("Handle"); handle.transform.SetParent(ha.transform, false);
        var hrt = handle.AddComponent<RectTransform>();
        hrt.sizeDelta = new Vector2(size.y, 0f);   // square handle, full height
        var hImg = handle.AddComponent<Image>(); hImg.color = new Color(0.86f,0.89f,0.96f,1f);

        slider.fillRect      = fillrt;
        slider.handleRect    = hrt;
        slider.targetGraphic = hImg;
        slider.direction     = Slider.Direction.LeftToRight;
        slider.minValue      = min;
        slider.maxValue      = max;
        slider.wholeNumbers  = true;
        slider.value         = 0f;
        slider.onValueChanged.AddListener(onChange);
        return slider;
    }

    void OnRaisePointClicked(HexTile tile)
    {
        // Double-click the same settlement → focus the camera on it.
        if (tile == _lastSettleClickTile && Time.unscaledTime - _lastSettleClickTime < 0.35f)
        {
            var cam = Camera.main;
            var cc  = cam != null ? cam.GetComponent<CameraController>() : null;
            cc?.FocusHex(tile);
        }
        _lastSettleClickTile = tile;
        _lastSettleClickTime = Time.unscaledTime;
        _raisePoint = tile;
        PopulateArmyMenu();
    }

    // R5 — returns MEN of this type in the army (regiment headcount), not unit entries.
    int CountInArmy(int armyIdx, UnitData.UnitType type)
    {
        var army = GameManager.Instance.GetArmy(armyIdx);
        if (army == null || army.Units == null) return 0;
        int n = 0;
        foreach (var u in army.Units) if (u.IsAlive && u.Type == type) n += u.Men;
        return n;
    }

    static string CostStr(GameManager.RecruitCost c)
    {
        var parts = new List<string>();
        if (c.Food  > 0) parts.Add($"F{UINum.Fmt(c.Food)}");
        if (c.Wood  > 0) parts.Add($"W{UINum.Fmt(c.Wood)}");
        if (c.Stone > 0) parts.Add($"S{UINum.Fmt(c.Stone)}");
        if (c.Gold  > 0) parts.Add($"G{UINum.Fmt(c.Gold)}");
        if (c.Mana  > 0) parts.Add($"M{UINum.Fmt(c.Mana)}");
        parts.Add(c.Mana > 0 && c.Food == 0 && c.Gold == 0 ? $"+{UINum.Fmt(c.Pop)} magepop" : $"+{UINum.Fmt(c.Pop)} pop");
        return string.Join("  ", parts);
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

    // ── Hover name label ─────────────────────────────────────────────────────────

    void BuildHoverLabel()
    {
        var panel = NewPanel(_canvas.gameObject, "HoverName",
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-12), V2(380,42),
            new Color(0.06f,0.09f,0.16f,0.82f));
        AddPanelOutline(panel, new Color(0.30f,0.42f,0.62f));
        _hoverLabel = NewTxt(panel, "", 22, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0,0), V2(368,34));
        _hoverLabel.color = new Color(0.92f,0.92f,0.78f);
        panel.SetActive(false);
    }

    // ── Capital-site start flow ─────────────────────────────────────────────────

    // Top-centre banner shown from name-submit until the capital is founded.
    void BuildCapitalPrompt()
    {
        var panel = NewPanel(_canvas.gameObject, "CapitalPrompt",
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-64), V2(480,52),
            new Color(0.10f,0.13f,0.21f,0.94f));
        AddPanelOutline(panel, new Color(0.85f,0.72f,0.30f));
        _capitalPrompt = panel;

        var t = NewTxt(panel, "Select a hex to found your capital.", 20, FontStyle.Bold,
            TextAnchor.MiddleCenter,
            V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0,0), V2(460,40));
        t.color = new Color(0.95f,0.90f,0.66f);

        panel.SetActive(false);
    }

    // Floating "Found Capital Here" button; hidden until a valid site is clicked, then pinned
    // over that hex by LateUpdate. Click opens the confirm box → GameManager.FoundCapital(site).
    void BuildFoundCapitalButton()
    {
        _foundCapBtn = NewBtn(_canvas.gameObject, "Found Capital Here", 22,
            V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f),
            V2(0,0), V2(300,72), new Color(0.62f,0.50f,0.16f));
        AddPanelOutline(_foundCapBtn.gameObject, new Color(0.95f,0.80f,0.34f));
        _foundCapBtn.onClick.AddListener(() =>
        {
            if (_capitalSite == null) return;
            var site = _capitalSite;
            ShowConfirm("Found your capital here?",
                        () => GameManager.Instance.FoundCapital(site));
            _foundCapBtn.gameObject.SetActive(false);   // hide once the confirm is up
        });
        _foundCapBtn.gameObject.SetActive(false);
    }

    // ════════════════════════════════════════════════════════════════════════════
    // Army action bar (Move / Camp / Occupy)
    // ════════════════════════════════════════════════════════════════════════════

    void BuildActionBar()
    {
        BuildActionIcons();

        var bar = NewPanel(_canvas.gameObject, "ActionBar",
            V2(0.5f,0f), V2(0.5f,0f), V2(0.5f,0f), V2(0,120), V2(290,76),
            new Color(0.06f,0.09f,0.16f,0.92f));
        AddPanelOutline(bar, new Color(0.30f,0.42f,0.62f));
        _actionBar = bar;

        MakeActionButton(bar, -92f, _icnMove, "Move",
            () => { GameManager.Instance.ArmMove(); ShowTooltip("Click a hex to move"); });
        _campBtn = MakeActionButton(bar, 0f, _icnCamp, "Camp", OnCampButton);
        MakeActionButton(bar, 92f, _icnOccupy, "Occupy", OnOccupyButton);
        _campBtnIcon = _campBtn.transform.Find("Icn").GetComponent<Image>();

        // tooltip ribbon above the bar
        var tip = NewPanel(bar, "Tip", V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,30), V2(220,30),
            new Color(0.06f,0.09f,0.16f,0.95f));
        AddPanelOutline(tip, new Color(0.40f,0.55f,0.75f));
        _btnTooltip = tip;
        _btnTooltipTxt = NewTxt(tip, "", 16, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0,0), V2(212,24));
        _btnTooltipTxt.color = new Color(0.92f,0.92f,0.78f);
    }

    Button MakeActionButton(GameObject bar, float x, Sprite icon, string tip,
                            UnityEngine.Events.UnityAction onClick)
    {
        var btn = NewBtn(bar, "", 1, V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f),
            V2(x,0), V2(80,58), new Color(0.18f,0.24f,0.34f));
        var icnGO = new GameObject("Icn");
        icnGO.transform.SetParent(btn.transform, false);
        Rt(icnGO, V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0,0), V2(44,44));
        var img = icnGO.AddComponent<Image>(); img.sprite = icon; img.preserveAspect = true;
        btn.onClick.AddListener(onClick);
        AddHoverTooltip(btn.gameObject, tip);
        return btn;
    }

    void AddHoverTooltip(GameObject go, string text)
    {
        var et = go.AddComponent<UnityEngine.EventSystems.EventTrigger>();
        var enter = new UnityEngine.EventSystems.EventTrigger.Entry
            { eventID = UnityEngine.EventSystems.EventTriggerType.PointerEnter };
        enter.callback.AddListener(_ => ShowTooltip(text));
        et.triggers.Add(enter);
        var exit = new UnityEngine.EventSystems.EventTrigger.Entry
            { eventID = UnityEngine.EventSystems.EventTriggerType.PointerExit };
        exit.callback.AddListener(_ => HideTooltip());
        et.triggers.Add(exit);
    }

    void ShowTooltip(string text)
    {
        if (_btnTooltip == null) return;
        _btnTooltipTxt.text = text;
        _btnTooltip.SetActive(true);
    }
    void HideTooltip() { if (_btnTooltip != null) _btnTooltip.SetActive(false); }

    void OnCampButton()
    {
        var gm = GameManager.Instance;
        if (gm.ActiveArmy != null && gm.ActiveArmy.IsCamped) gm.DismantleCamp();
        else gm.StartCamp();
    }

    void OnOccupyButton()
    {
        if (!GameManager.Instance.CanOccupyCurrent())
        {
            ShowConfirm("Can't occupy — enemy units defend this territory.\nDefeat them first.", null);
            return;
        }
        ShowConfirm("Occupy this territory?\nIt will take about 5 seconds.",
                    () => GameManager.Instance.StartOccupyCurrent());
    }

    void OnMoveConfirmRequested(HexTile target, int secs)
    {
        ShowConfirm($"Move army here?\nTravel time: about {secs}s.",
                    () => GameManager.Instance.ConfirmMove(target));
    }

    void OnArmyCampChanged(int idx, bool camped)
    {
        if (GameManager.Instance == null || idx != GameManager.Instance.ActiveArmyIndex) return;
        if (_campBtnIcon != null) _campBtnIcon.sprite = camped ? _icnDismantle : _icnCamp;
    }

    // ── Reusable confirm box ────────────────────────────────────────────────────

    private GameObject _confirmPanel;   // the dialog card (PopIn'd); _confirmBox is its full-screen overlay

    void BuildConfirmBox()
    {
        // Full-screen MODAL overlay: a dim, raycast-blocking backdrop so map clicks are ignored
        // while a confirm dialog is open (UX fix — stray clicks no longer re-pick a capital site).
        var overlay = NewPanel(_canvas.gameObject, "ConfirmOverlay",
            V2(0,0), V2(1,1), V2(0.5f,0.5f), V2(0,0), V2(0,0), new Color(0,0,0,0.45f));
        _confirmBox = overlay;

        var panel = NewPanel(overlay, "ConfirmPanel",
            V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0,0), V2(430,190),
            new Color(0.08f,0.11f,0.18f,0.98f));
        AddPanelOutline(panel, new Color(0.40f,0.55f,0.75f));
        _confirmPanel = panel;

        _confirmText = NewTxt(panel, "", 19, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-46), V2(390,84));
        _confirmText.color = new Color(0.92f,0.92f,0.80f);

        var yes = NewBtn(panel, "Yes", 20, V2(0.5f,0f), V2(0.5f,0f), V2(0.5f,0f),
            V2(-96,20), V2(160,50), new Color(0.20f,0.42f,0.20f));
        yes.onClick.AddListener(() => { var cb = _confirmYes; HideConfirm(); cb?.Invoke(); });
        var no = NewBtn(panel, "No", 20, V2(0.5f,0f), V2(0.5f,0f), V2(0.5f,0f),
            V2(96,20), V2(160,50), new Color(0.45f,0.20f,0.18f));
        no.onClick.AddListener(HideConfirm);
    }

    void ShowConfirm(string text, System.Action onYes)
    {
        _confirmText.text = text; _confirmYes = onYes;
        _confirmBox.SetActive(true);   // overlay blocks map clicks immediately
        PopIn(_confirmPanel);          // animate just the card (not the full-screen dim)
    }
    void HideConfirm()
    {
        _confirmYes = null;
        if (_confirmBox != null) _confirmBox.SetActive(false);
        if (GameManager.Instance != null) { GameManager.Instance.ClearMovePath(); GameManager.Instance.CancelMoveArm(); }
    }

    // ── Procedural action icons ─────────────────────────────────────────────────

    void BuildActionIcons()
    {
        _icnMove      = MakeIcon(DrawArrow);
        _icnCamp      = MakeIcon(DrawTent);
        _icnDismantle = MakeIcon(DrawX);
        _icnOccupy    = MakeIcon(DrawFlag);
    }

    static Sprite MakeIcon(System.Action<Texture2D> draw)
    {
        const int S = 48;
        var t = new Texture2D(S, S, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        for (int y = 0; y < S; y++) for (int x = 0; x < S; x++) t.SetPixel(x, y, new Color(0,0,0,0));
        draw(t); t.Apply();
        return Sprite.Create(t, new Rect(0,0,S,S), new Vector2(0.5f,0.5f), S);
    }

    static void IFill(Texture2D t, int x0, int y0, int w, int h, Color c)
    {
        for (int y = y0; y < y0 + h; y++) for (int x = x0; x < x0 + w; x++)
            if (x >= 0 && x < t.width && y >= 0 && y < t.height) t.SetPixel(x, y, c);
    }

    static void DrawArrow(Texture2D t)
    {
        var c = Color.white;
        IFill(t, 8, 20, 20, 8, c);                                  // shaft
        for (int dx = 0; dx < 14; dx++) { int half = 14 - dx; IFill(t, 26 + dx, 24 - half, 1, 2*half, c); }
    }
    static void DrawTent(Texture2D t)
    {
        var c = Color.white;
        for (int dy = 0; dy < 24; dy++) IFill(t, 24 - dy, 13 + dy, 2*dy + 1, 1, c);   // triangle
        IFill(t, 22, 13, 4, 10, new Color(0.1f,0.1f,0.1f));                            // door
    }
    static void DrawX(Texture2D t)
    {
        var c = Color.white;
        for (int i = 0; i < 28; i++) { IFill(t, 10 + i, 10 + i, 4, 4, c); IFill(t, 10 + i, 38 - i, 4, 4, c); }
    }
    static void DrawFlag(Texture2D t)
    {
        var c = Color.white;
        IFill(t, 14, 8, 4, 32, c);          // pole
        IFill(t, 18, 26, 16, 12, new Color(0.85f,0.2f,0.2f));   // flag
    }

    // ── Resource glyphs (drawn white; tinted to the resource colour where used) ──
    static void ICircle(Texture2D t, int cx, int cy, int r, Color c)
    {
        for (int y = cy - r; y <= cy + r; y++)
            for (int x = cx - r; x <= cx + r; x++)
            { int dx = x - cx, dy = y - cy; if (dx*dx + dy*dy <= r*r) IFill(t, x, y, 1, 1, c); }
    }
    static void IDiamondF(Texture2D t, int cx, int cy, int r, Color c)
    {
        for (int y = cy - r; y <= cy + r; y++)
            for (int x = cx - r; x <= cx + r; x++)
                if (Mathf.Abs(x - cx) + Mathf.Abs(y - cy) <= r) IFill(t, x, y, 1, 1, c);
    }
    static void DrawTri(Texture2D t)   // up-triangle
    { var c = Color.white; for (int dy = 0; dy < 30; dy++) IFill(t, 24 - dy, 10 + dy, 2*dy + 1, 1, c); }
    static void DrawLog(Texture2D t)   { IFill(t, 8, 18, 32, 12, Color.white); }
    static void DrawSquare(Texture2D t){ IFill(t, 12, 12, 24, 24, Color.white); }
    static void DrawCoin(Texture2D t)  { ICircle(t, 24, 24, 16, Color.white); }
    static void DrawGem(Texture2D t)   { IDiamondF(t, 24, 24, 17, Color.white); }
    static void DrawPerson(Texture2D t)
    {
        var c = Color.white;
        ICircle(t, 24, 33, 8, c);            // head
        for (int dy = 0; dy < 18; dy++) { int half = 6 + dy / 2; IFill(t, 24 - half, 24 - dy, 2*half, 1, c); } // body
    }
    static void DrawSword(Texture2D t)
    {
        var c = Color.white;
        IFill(t, 22, 12, 4, 26, c);          // blade
        IFill(t, 14, 16, 20, 4,  c);         // crossguard
        IFill(t, 22, 8,  4, 5,   c);         // pommel/tip
    }
    static void DrawIngot(Texture2D t)       // trapezoidal metal bar
    {
        var c = Color.white;
        for (int dy = 0; dy < 14; dy++)      // narrows toward the top → trapezoid
            IFill(t, 12 + dy, 18 + dy, 24 - 2*dy, 1, c);
        IFill(t, 10, 16, 28, 3, c);          // base lip
    }
}

/// <summary>
/// Shared player-facing number formatter (HUD readouts, costs, incomes, counts).
///   • below 10,000 → grouped with thousands commas  ("1,234", "9,999", "0")
///   • 10,000 and above → 1-decimal k/m/b abbreviation, trailing ".0" dropped
///     ("10k", "12.3k", "1.2m", "3.4b")
///   • negatives keep a leading "-"
/// Abbreviation TRUNCATES toward zero (integer math) so 1,250,000 → "1.2m" exactly.
/// </summary>
internal static class UINum
{
    public static string Fmt(long n)
    {
        if (n < 0) return "-" + Fmt(n == long.MinValue ? long.MaxValue : -n);
        if (n < 10000) return n.ToString("#,0");   // "0", "999", "1,234", "9,999"

        long div; string suf;
        if      (n >= 1_000_000_000L) { div = 100_000_000L; suf = "b"; }
        else if (n >= 1_000_000L)     { div = 100_000L;     suf = "m"; }
        else                          { div = 100L;         suf = "k"; }

        long tenths = n / div;                 // truncated (value × 10)
        long whole  = tenths / 10;
        long frac   = tenths % 10;
        return frac == 0 ? $"{whole}{suf}" : $"{whole}.{frac}{suf}";
    }

    public static string Fmt(int n) => Fmt((long)n);
}
