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

    // ── R5: research / tech-tree panel (3 tabs, parchment-styled; opened from a built University) ──
    private GameObject _researchPanel;
    private Text       _researchTitle;
    private Text       _researchSlotsTxt;     // "Slots: used/max" + active-research header line
    private GameObject _researchContent;      // scroll content body items parented here
    private readonly Button[] _researchTabBtns = new Button[3];
    private ResearchTab _researchTab = ResearchTab.Military;
    private readonly List<GameObject> _researchBodyGOs = new List<GameObject>();
    private int _hudSlots = 1;                 // army-slot count the command strip was last built for

    // ── R5 Stage 2 — Development HUD (roads indicator + on-map exchange) ──
    private GameObject _roadChip;              // "Roads · Tier N" badge (shown once a Roads node is researched)
    private Text       _roadChipTxt;
    private Button     _exchangeIconBtn;       // opens the resource-exchange panel (shown once dev_market done)
    private GameObject _exchangePanel;         // the parchment exchange window
    private Text       _exchangeFromTxt, _exchangeToTxt, _exchangeAmtTxt, _exchangeYieldTxt;
    private Button     _exchangeDoBtn;
    private int        _exFrom = 3, _exTo = 0, _exAmt = 10;   // default: Gold → Food, 10
    private static readonly string[] s_resNames = { "Food", "Wood", "Stone", "Gold", "Mana", "Metal" };

    // Wall card sub-elements (capital only; rebuilt as part of the scroll body)
    private Button _wallBuildBtn;
    private Text   _wallCountdownTxt;
    private Text   _wallBuiltTxt;
    private GameManager.WallState _lastWallState = GameManager.WallState.NotBuilt;

    // ── Army HUD (bottom centre) ──────────────────────────────────────────────
    private GameObject _armyHUD;
    private Button[] _armyBtns = new Button[GameManager.MAX_ARMIES];

    // ── R4: army-management menu ────────────────────────────────────────────────
    private GameObject _armyMenu;
    private Text       _armyMenuReadout;
    private Button[]   _menuArmyBtns = new Button[GameManager.MAX_ARMIES];
    private int        _menuArmyIdx;            // army being raised into / disbanded from
    private HexTile    _raisePoint;             // selected settlement to raise from
    private readonly List<GameObject> _armyMenuBodyGOs = new List<GameObject>();
    private GameObject _armyMenuContent;        // scroll content for the recruit lists
    private HexTile    _lastSettleClickTile;    // double-click → FocusHex tracking
    private float      _lastSettleClickTime;

    // R6 — slider+field recruit/disband trainer (single-field design, shared-headroom budget).
    private readonly Dictionary<UnitData.UnitType, Slider>     _recruitSliders   = new Dictionary<UnitData.UnitType, Slider>();
    private readonly Dictionary<UnitData.UnitType, InputField> _recruitFields    = new Dictionary<UnitData.UnitType, InputField>();
    private readonly Dictionary<UnitData.UnitType, Text>       _recruitPctTxts   = new Dictionary<UnitData.UnitType, Text>();
    private readonly Dictionary<UnitData.UnitType, Text>       _recruitCostTxts  = new Dictionary<UnitData.UnitType, Text>();
    private readonly Dictionary<UnitData.UnitType, int>        _rowMen           = new Dictionary<UnitData.UnitType, int>();  // canonical chosen men per row
    private readonly Dictionary<UnitData.UnitType, int>        _rowCeil          = new Dictionary<UnitData.UnitType, int>();  // independent per-row ceiling (afford/mage/regiment)
    private Image _capBarFill;                  // budget bar fill (fielded + this-batch men)
    private Text  _capBarTxt;
    private float _capBarFullW;                 // full pixel width the fill maps to
    private bool  _recruitSliderGuard;          // re-entrancy guard while clamping sliders/fields
    private bool  _disbandMode;                 // false = RECRUIT, true = DISBAND (same rows, subtract)
    private Button _modeRecruitBtn, _modeDisbandBtn;   // top RECRUIT/DISBAND toggle
    private Button _commitBtn; private Text _commitBtnLbl;   // Train/Disband commit button (label tracks mode)

    private static readonly UnitData.UnitType[] AllUnitTypes =
    {
        UnitData.UnitType.Swordsman, UnitData.UnitType.Spearman, UnitData.UnitType.Archer,
        UnitData.UnitType.Knight,    UnitData.UnitType.Siege,    UnitData.UnitType.Mage,
    };

    // ── Army action bar (Move / Camp / Occupy) ─────────────────────────────────
    private GameObject _actionBar;
    private Button     _campBtn;
    private Image      _campBtnIcon;
    // Movement verbs + Disband are gated on the active army having men; Recruit stays reachable
    // whenever a Barracks exists so the FIRST army can be trained. (see RefreshArmyHUDVisibility)
    private GameObject  _stripMoveBtn, _stripOccupyBtn, _stripDisbandBtn, _stripRecruitBtn;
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
        new Color(0.30f, 0.75f, 0.30f),   // Army 2 active  (green)
        new Color(0.70f, 0.35f, 0.80f),   // Army 3 active  (purple)
        new Color(0.85f, 0.75f, 0.20f),   // Army 4 active  (gold)
    };
    private static readonly Color[] ArmyDimColors =
    {
        new Color(0.10f, 0.26f, 0.48f),   // Army 0 dimmed
        new Color(0.48f, 0.26f, 0.05f),   // Army 1 dimmed
        new Color(0.14f, 0.38f, 0.14f),   // Army 2 dimmed
        new Color(0.36f, 0.17f, 0.42f),   // Army 3 dimmed
        new Color(0.44f, 0.38f, 0.10f),   // Army 4 dimmed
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
        BuildResearchPanel();
        BuildDevHud();
        BuildExchangePanel();
        BuildHoverLabel();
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
        _researchPanel.SetActive(false);
        _exchangePanel.SetActive(false);
        // Dev HUD chips stay hidden until their research is done (RefreshDevHud drives visibility).
        if (_roadChip != null)        _roadChip.SetActive(false);
        if (_exchangeIconBtn != null) _exchangeIconBtn.gameObject.SetActive(false);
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
        gm.OnResearchChanged      += OnResearchChanged;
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
        RefreshDevHud();    // dev HUD chips reflect any already-researched roads / market (none at start)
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
        gm.OnResearchChanged      -= OnResearchChanged;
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

    /// <summary>Shows the left command strip when the active army has men OR a Barracks exists (so the
    /// FIRST army is trainable — Recruit must stay reachable from zero men). The movement verbs
    /// (Move/Camp/Occupy) and Disband are gated on the active army actually having men.</summary>
    void RefreshArmyHUDVisibility()
    {
        if (_armyHUD == null) return;
        var gm = GameManager.Instance;
        if (gm == null) return;

        bool hasMen     = gm.ActiveArmy != null && gm.ActiveArmy.TotalMen > 0;
        bool canRecruit = gm.RaisePoints().Count > 0;
        bool show       = gm.CapitalFounded && (hasMen || canRecruit);
        _armyHUD.SetActive(show);
        if (!show) return;

        // Movement verbs + Disband only make sense with troops in the field; Recruit when a Barracks exists.
        if (_stripMoveBtn    != null) _stripMoveBtn.SetActive(hasMen);
        if (_campBtn         != null) _campBtn.gameObject.SetActive(hasMen);
        if (_stripOccupyBtn  != null) _stripOccupyBtn.SetActive(hasMen);
        if (_stripDisbandBtn != null) _stripDisbandBtn.SetActive(hasMen);
        if (_stripRecruitBtn != null) _stripRecruitBtn.SetActive(canRecruit);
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
        // R5 — Gold/Mana change every tick; refresh tech-tree affordability so buttons aren't stale.
        if (_researchPanel != null && _researchPanel.activeSelf) PopulateResearch();
        // R5 Stage 2 — keep the open exchange panel's affordability / yield current as stocks change.
        if (_exchangePanel != null && _exchangePanel.activeSelf) PopulateExchange();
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
        name.color = ParchmentTheme.TextInk(new Color(0.92f,0.90f,0.74f));

        var d = NewTxt(card, desc, 13, FontStyle.Normal, TextAnchor.UpperLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(12,-34), V2(216,34));
        d.color = ParchmentTheme.TextInk(new Color(0.78f,0.80f,0.70f));

        // Headline tier-1 figures (only the non-zero ones).
        var stats = NewTxt(card, TierHeadline(t1), 13, FontStyle.Bold, TextAnchor.UpperLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(12,-70), V2(290,20));
        stats.color = ParchmentTheme.TextInk(new Color(0.70f,0.86f,0.66f));

        var cost = NewTxt(card, "Cost: " + TierCostString(t1), 13, FontStyle.Normal, TextAnchor.UpperLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(12,-92), V2(290,20));
        cost.color = ParchmentTheme.TextInk(new Color(0.82f,0.80f,0.62f));

        // When the Build button is disabled by cost, spell out the shortfall.
        if (!can)
        {
            string need = CostShortfall(t1);
            if (!string.IsNullOrEmpty(need))
            {
                var hint = NewTxt(card, need, 13, FontStyle.Bold, TextAnchor.UpperLeft,
                    V2(0,1), V2(0,1), V2(0,1), V2(12,-114), V2(290,20));
                hint.color = ParchmentTheme.TextInk(new Color(0.95f,0.45f,0.40f));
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
            hdr.color = ParchmentTheme.TextInk(new Color(0.92f,0.86f,0.55f));
            _settleBodyGOs.Add(hdr.gameObject);
            y -= 36f;

            _settleCountdownTxt = NewTxt(_settleContent, Mathf.CeilToInt(tile.SettleTimeRemaining) + "s", 32,
                FontStyle.Bold, TextAnchor.MiddleCenter,
                V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0, y), V2(270, 44));
            _settleCountdownTxt.color = ParchmentTheme.TextInk(new Color(1f,0.82f,0.18f));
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
                mx.color = ParchmentTheme.TextInk(new Color(0.85f,0.78f,0.45f));
                _settleBodyGOs.Add(mx.gameObject);
                y -= 36f;
            }
            else
            {
                var nt = Settlements.Get(tile.Settle, tile.SettleTier + 1);
                var uh = NewTxt(_settleContent, $"Upgrade → {nt.DisplayName}", 17, FontStyle.Bold,
                    TextAnchor.MiddleLeft, V2(0,1), V2(0,1), V2(0,1), V2(16, y), V2(274, 24));
                uh.color = ParchmentTheme.TextInk(new Color(0.90f,0.84f,0.55f));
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
        hdr.color = ParchmentTheme.TextInk(new Color(0.90f,0.84f,0.55f));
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

                    // R5 — a built University is the door to the research tech tree.
                    if (b.Kind == BuildingKind.University && b.State == SlotState.Built)
                    {
                        var resBtn = NewBtn(_settleContent, "Research", 14,
                            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0, y), V2(200, 30),
                            ParchmentTheme.Gilt);
                        resBtn.onClick.AddListener(OpenResearch);
                        _settleBodyGOs.Add(resBtn.gameObject);
                        y -= 38f;
                    }
                }
        }

        // ── Build group (kinds not yet present) ──────────────────────────────
        // R5 Stage 2 — research-gated kinds (Magic Tower / Embassy) are HIDDEN until unlocked.
        bool anyToAdd = false;
        for (int i = 0; i < avail.Count; i++)
            if (tile.GetBuilding(avail[i]) == null && gm.IsBuildingUnlocked(avail[i])) { anyToAdd = true; break; }

        if (anyToAdd)
        {
            y = AddCollapseHeader("bld_build", "Build", y, out bool expBuild);
            if (expBuild)
                for (int i = 0; i < avail.Count; i++)
                {
                    var kind = avail[i];
                    if (tile.GetBuilding(kind) != null) continue;
                    if (!gm.IsBuildingUnlocked(kind)) continue;   // research-gated, not yet unlocked
                    var d = BuildingCatalog.Get(kind, 1);

                    y = AddStatLine($"{d.DisplayName}  ·  {BuildCostString(d)}  ·  {Mathf.RoundToInt(d.BuildSeconds)}s", y,
                                    new Color(0.80f,0.82f,0.70f));

                    bool canB = gm.CanBuildBuilding(tile, kind);
                    // R5 — surface the concurrent-build limiter ("build slots full") as a disabled-button
                    // reason, matching the "Requires tier N" pattern above.
                    bool slotsFull = !canB && gm.AtBuildLimit;
                    string buildLbl = slotsFull
                        ? $"Build slots full ({gm.ActiveBuilds}/{gm.BuildLimit})"
                        : $"Build {d.DisplayName}";
                    var bb = NewBtn(_settleContent, buildLbl, 13,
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
        t.color = ParchmentTheme.TextInk(col);   // flip the legacy light stat color to readable ink on paper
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
        if (lbl != null) { lbl.alignment = TextAnchor.MiddleLeft; lbl.color = ParchmentTheme.TextInk(new Color(0.90f,0.84f,0.55f)); }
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
        _wallCountdownTxt.color = ParchmentTheme.TextInk(new Color(1f,0.82f,0.18f));

        _wallBuiltTxt = NewTxt(card, "Built", 17, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,0f), V2(0.5f,0f), V2(0.5f,0f), V2(0,12), V2(150,44));
        _wallBuiltTxt.color = ParchmentTheme.TextInk(new Color(0.38f,0.85f,0.38f));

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
        SetFlashText(_foodTxt,  FmtRes(_foodTxt,  f), f, ref _lastFood,  ParchmentTheme.OnPaper(new Color(1.00f, 0.88f, 0.20f)));
        SetFlashText(_woodTxt,  FmtRes(_woodTxt,  w), w, ref _lastWood,  ParchmentTheme.OnPaper(new Color(0.38f, 0.85f, 0.38f)));
        SetFlashText(_stoneTxt, FmtRes(_stoneTxt, s), s, ref _lastStone, ParchmentTheme.OnPaper(new Color(0.75f, 0.75f, 0.82f)));
        SetFlashText(_goldTxt,  FmtRes(_goldTxt,  g), g, ref _lastGold,  ParchmentTheme.OnPaper(new Color(0.98f, 0.80f, 0.25f)));
        SetFlashText(_manaTxt,  FmtRes(_manaTxt,  m), m, ref _lastMana,  ParchmentTheme.OnPaper(new Color(0.62f, 0.55f, 1.00f)));

        var gm = GameManager.Instance;
        if (gm != null)
            SetFlashText(_metalTxt, FmtRes(_metalTxt, gm.Metal), gm.Metal, ref _lastMetal,
                         ParchmentTheme.OnPaper(new Color(0.60f, 0.70f, 0.84f)));
    }

    void OnPopulationChanged(int people, int popCap, int armyCap)
    {
        UpdatePopulationDisplay(people, popCap, armyCap);
    }

    void UpdatePopulationDisplay(int people, int popCap, int armyCap)
    {
        SetFlashText(_peopleTxt, $"{FmtRes(_peopleTxt, people)}/{FmtRes(_peopleTxt, popCap)}", people, ref _lastPeople,
            ParchmentTheme.OnPaper(new Color(0.95f, 0.78f, 0.55f)));

        // R5 — Army row now shows fielded MEN / MobilizableMen (the hard 8%-of-pop cap), summed
        // across all armies. (ArmyCap is still computed but no longer the army limiter.)
        int men = 0, mobCap = 0;
        var gm = GameManager.Instance;
        if (gm != null)
        {
            for (int i = 0; i < gm.ArmySlots; i++)
            {
                var a = gm.GetArmy(i);
                if (a != null) men += a.TotalMen;
            }
            mobCap = gm.MobilizableMen;
        }
        SetFlashText(_armyTxt, $"{FmtRes(_armyTxt, men)}/{FmtRes(_armyTxt, mobCap)}", men, ref _lastArmy,
            ParchmentTheme.OnPaper(new Color(0.80f, 0.62f, 0.55f)));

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
        int slots = GameManager.Instance != null ? GameManager.Instance.ArmySlots : 1;
        for (int i = 0; i < slots; i++)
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
        // Switching the active army may flip strip visibility (the new army may have no men).
        RefreshArmyHUDVisibility();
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
        inputImg.color = ParchmentTheme.Inset;   // recessed paper trough
        AddPanelOutline(inputBG, ParchmentTheme.FrameKeyline);

        _nameInput = inputBG.AddComponent<InputField>();
        _nameInput.targetGraphic = inputImg;

        var ph = SubTxt(inputBG, "Name...", 20, TextAnchor.MiddleLeft,
                        V2(0,0), V2(1,1), V2(0,0), V2(8,0), V2(-8,0));
        ph.color     = new Color(ParchmentTheme.InkDim.r, ParchmentTheme.InkDim.g, ParchmentTheme.InkDim.b, 0.6f);
        ph.fontStyle = FontStyle.Italic;
        _nameInput.placeholder = ph;

        var it = SubTxt(inputBG, "", 20, TextAnchor.MiddleLeft,
                        V2(0,0), V2(1,1), V2(0,0), V2(8,0), V2(-8,0));
        it.color = ParchmentTheme.InkPrimary;   // dark ink on the light trough (was invisible InkPrimary-on-navy)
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
        _starveTxt.color = ParchmentTheme.TextInk(new Color(0.95f, 0.35f, 0.30f));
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
        // Parchment: darken the resource hue so the icon reads on paper (keeps identity).
        img.sprite = icon; img.preserveAspect = true; img.color = ParchmentTheme.OnPaper(col);

        float vx = x + iconSize + 6f;
        var val = NewTxt(panel, "0", fs, FontStyle.Bold, TextAnchor.MiddleLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(vx, yTop), V2(cellW - iconSize - 10f, cellH));
        val.color = ParchmentTheme.OnPaper(col);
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
        _terrInfo.color = ParchmentTheme.TextInk(new Color(0.88f,0.88f,0.72f));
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
        _settleSubtitle.color = ParchmentTheme.TextInk(new Color(0.82f,0.78f,0.62f));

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

    // ── Left command strip (army selector + Move/Camp/Occupy + Recruit/Disband) ──
    // One left-anchored HORIZONTAL strip. Replaces the old bottom-centre ArmyHUD + ActionBar.
    // _armyHUD and _actionBar both point at this strip (legacy refs); visibility is driven solely
    // by RefreshArmyHUDVisibility (active army must have men).
    void BuildArmyHUD()
    {
        BuildActionIcons();

        var gm0 = GameManager.Instance;
        int slots = gm0 != null ? gm0.ArmySlots : 1;
        _hudSlots = slots;   // R5 — remember the slot count this strip was built for (rebuild trigger)

        // Layout metrics — left→right.
        const float pad = 10f, h = 64f;
        const float chipW = 46f, chipH = 44f, chipGap = 4f;
        const float iconW = 84f, iconGap = 6f;
        const float txtW = 88f, txtGap = 6f, sectGap = 14f;

        float chipsW = slots * chipW + (slots - 1) * chipGap;
        float iconsW = 3 * iconW + 2 * iconGap;
        float rdW    = 2 * txtW + txtGap;
        float W      = pad * 2 + chipsW + sectGap + iconsW + sectGap + rdW;

        var bar = NewPanel(_canvas.gameObject, "CommandStrip",
            V2(0f,0.42f), V2(0f,0.42f), V2(0f,0.5f),
            V2(16f, 0f), V2(W, h), new Color(0.06f,0.09f,0.16f,0.92f));
        AddPanelOutline(bar, new Color(0.30f,0.42f,0.62f));
        _armyHUD = bar; _actionBar = bar;   // single strip drives both legacy refs

        // Running left-edge cursor → strip-center-relative x (MakeActionButton/NewBtn anchor center).
        float cx = pad;
        float CenterX(float w) { float c = (cx + w * 0.5f) - W * 0.5f; cx += w; return c; }

        // 1) Army 1–N selector chips (only unlocked slots; keep Active/Dim colours).
        for (int i = 0; i < slots; i++)
        {
            int idx = i;
            float x = CenterX(chipW); cx += chipGap;
            _armyBtns[i] = NewBtn(bar, (i + 1).ToString(), 18,
                V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f),
                V2(x, 0f), V2(chipW, chipH), ArmyDimColors[i]);
            AddHoverTooltip(_armyBtns[i].gameObject, "Select Army " + (i + 1));
            _armyBtns[i].onClick.AddListener(() => GameManager.Instance.SelectArmy(idx));
        }
        cx += sectGap - chipGap;   // cancel the trailing chipGap, add the section gap

        // 2) Move / Camp / Occupy (reuse MakeActionButton + icons). Stored so they can be hidden
        //    when the active army has no men (movement verbs are meaningless without troops).
        float mx = CenterX(iconW); cx += iconGap;
        _stripMoveBtn = MakeActionButton(bar, mx, _icnMove, "Move",
            () => { GameManager.Instance.ArmMove(); ShowTooltip("Click a hex to move"); }).gameObject;
        float cax = CenterX(iconW); cx += iconGap;
        _campBtn = MakeActionButton(bar, cax, _icnCamp, "Camp", OnCampButton);
        _campBtnIcon = _campBtn.transform.Find("Icn").GetComponent<Image>();
        float ox = CenterX(iconW); cx += sectGap;
        _stripOccupyBtn = MakeActionButton(bar, ox, _icnOccupy, "Occupy", OnOccupyButton).gameObject;

        // 3) Recruit / Disband — open the army-management menu in the matching mode.
        float rx = CenterX(txtW); cx += txtGap;
        var rb = NewBtn(bar, "Recruit", 15, V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f),
            V2(rx, 0f), V2(txtW, chipH), new Color(0.20f,0.34f,0.50f));
        AddPanelOutline(rb.gameObject, new Color(0.40f,0.55f,0.80f));
        AddHoverTooltip(rb.gameObject, "Recruit men into this army");
        rb.onClick.AddListener(() => OpenArmyMenu(false));
        _stripRecruitBtn = rb.gameObject;

        float dx = CenterX(txtW);
        var db = NewBtn(bar, "Disband", 15, V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f),
            V2(dx, 0f), V2(txtW, chipH), new Color(0.45f,0.22f,0.20f));
        AddPanelOutline(db.gameObject, new Color(0.80f,0.50f,0.45f));
        AddHoverTooltip(db.gameObject, "Disband men from this army");
        db.onClick.AddListener(() => OpenArmyMenu(true));
        _stripDisbandBtn = db.gameObject;

        // Tooltip ribbon above the strip.
        var tip = NewPanel(bar, "Tip", V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,30), V2(220,30),
            new Color(0.06f,0.09f,0.16f,0.95f));
        AddPanelOutline(tip, new Color(0.40f,0.55f,0.75f));
        _btnTooltip = tip;
        _btnTooltipTxt = NewTxt(tip, "", 16, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0,0), V2(212,24));
        _btnTooltipTxt.color = ParchmentTheme.TextInk(new Color(0.92f,0.92f,0.78f));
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
        _armyMenuReadout.color = ParchmentTheme.TextInk(new Color(0.85f,0.85f,0.66f));

        // RECRUIT / DISBAND mode toggle (top-right). The same rows ADD men in RECRUIT mode and
        // SUBTRACT them in DISBAND mode; PopulateArmyMenu reads _disbandMode to rebuild accordingly.
        _modeRecruitBtn = NewBtn(panel, "RECRUIT", 13,
            V2(1,1), V2(1,1), V2(1,1), V2(-104,-8), V2(94,26), new Color(0.20f,0.34f,0.50f));
        _modeRecruitBtn.onClick.AddListener(() => { _disbandMode = false; PopulateArmyMenu(); });
        _modeDisbandBtn = NewBtn(panel, "DISBAND", 13,
            V2(1,1), V2(1,1), V2(1,1), V2(-6,-8), V2(94,26), new Color(0.45f,0.22f,0.20f));
        _modeDisbandBtn.onClick.AddListener(() => { _disbandMode = true; PopulateArmyMenu(); });

        // Army target toggle
        NewTxt(panel, "Into army:", 16, FontStyle.Normal, TextAnchor.MiddleRight,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(-150,-92), V2(120,26));
        int armySlots = GameManager.Instance != null ? GameManager.Instance.ArmySlots : 1;
        for (int i = 0; i < armySlots; i++)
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
            V2(0,1), V2(0,1), V2(0,1), V2(16,-124), V2(250,24)).color = ParchmentTheme.TextInk(new Color(0.78f,0.86f,0.98f));
        NewTxt(panel, "Amount (men)", 15, FontStyle.Bold, TextAnchor.MiddleLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(290,-124), V2(300,24)).color = ParchmentTheme.TextInk(new Color(0.78f,0.86f,0.98f));

        // Scrollable body region between the column headers and the bottom action row.
        _armyMenuContent = MakeScroll(panel, 150f, 60f, 8f);

        // Bottom action row (added after the scroll so it stays on top).
        // Commit — RECRUIT: trains every row's men via RecruitMen; DISBAND: removes them via DisbandMen.
        // Then rebuilds (rows reset to 0). Label tracks the active mode (set in PopulateArmyMenu).
        _commitBtn = NewBtn(panel, "Train", 18,
            V2(0.5f,0f), V2(0.5f,0f), V2(0.5f,0f), V2(-120,16), V2(220,40),
            new Color(0.20f,0.42f,0.22f));
        AddPanelOutline(_commitBtn.gameObject, new Color(0.40f,0.70f,0.42f));
        _commitBtnLbl = _commitBtn.transform.Find("Lbl").GetComponent<Text>();
        _commitBtn.onClick.AddListener(CommitArmyMenu);

        // Small Disband-evenly control kept alongside Train.
        var de = NewBtn(panel, "Disband Evenly (1)", 14,
            V2(0.5f,0f), V2(0.5f,0f), V2(0.5f,0f), V2(140,16), V2(190,34),
            new Color(0.45f,0.22f,0.20f));
        de.onClick.AddListener(() => { GameManager.Instance.DisbandEven(1); });

        // Paper + ink keyline (matches every other verified panel). The ornate hero frame is
        // available (StylePanel hero:true) but needs a ≥30px content margin added to this panel's
        // layout + a live look before enabling, so it can't overlap the title/X/toggle row.
        ParchmentTheme.StylePanel(panel, false);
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

    /// <summary>Open the army-management menu in RECRUIT (disband=false) or DISBAND (disband=true) mode,
    /// targeting the active army. Used by the command strip's Recruit / Disband buttons.</summary>
    void OpenArmyMenu(bool disband)
    {
        if (_armyMenu == null) return;
        _disbandMode = disband;
        _menuArmyIdx = GameManager.Instance.ActiveArmyIndex;
        var pts = GameManager.Instance.RaisePoints();
        if (_raisePoint == null || !pts.Contains(_raisePoint))
            _raisePoint = pts.Count > 0 ? pts[0] : null;
        PopulateArmyMenu();
        if (!_armyMenu.activeSelf) PopIn(_armyMenu);
    }

    void OnArmiesChanged()
    {
        // R5 — when research raises ArmySlots, the command strip + Army-target toggles were built for
        // the OLD slot count, so the newly-unlocked army has no selector chip / HUD button. Rebuild
        // them so the new army is selectable (the recruit/HUD auditor flagged this deferred gap).
        int slots = GameManager.Instance != null ? GameManager.Instance.ArmySlots : 1;
        if (slots != _hudSlots) RebuildArmyHUD();

        if (_armyMenu != null && _armyMenu.activeSelf) PopulateArmyMenu();
        UpdatePopulationDisplay(GameManager.Instance.People, GameManager.Instance.PopCap,
                                GameManager.Instance.ArmyCap);
        RefreshArmyHUDVisibility();   // army may have gained/lost its last men
    }

    /// <summary>Tears down and rebuilds the army command strip + army-management menu so they reflect
    /// the current ArmySlots count (chips/toggles for every unlocked army). Re-applies visibility +
    /// active highlight. Null-guarded; safe to call any time after the initial build.</summary>
    void RebuildArmyHUD()
    {
        var gm = GameManager.Instance;
        bool menuWasOpen = _armyMenu != null && _armyMenu.activeSelf;

        if (_armyHUD != null) Destroy(_armyHUD);
        for (int i = 0; i < _armyBtns.Length; i++) _armyBtns[i] = null;
        BuildArmyHUD();   // rebuilds the strip for the current slot count (sets _armyHUD/_actionBar)

        if (_armyMenu != null) Destroy(_armyMenu);
        for (int i = 0; i < _menuArmyBtns.Length; i++) _menuArmyBtns[i] = null;
        BuildArmyMenu();

        _hudSlots = gm != null ? gm.ArmySlots : 1;
        if (_btnTooltip != null) _btnTooltip.SetActive(false);   // fresh strip's tooltip starts hidden

        // Re-apply state the fresh objects don't know about yet.
        _armyMenu.SetActive(menuWasOpen);
        if (menuWasOpen) PopulateArmyMenu();
        int active = gm != null ? gm.ActiveArmyIndex : 0;
        RefreshArmyHUD(active);
        RefreshArmyHUDVisibility();
    }

    void OnResearchChanged()
    {
        if (_researchPanel != null && _researchPanel.activeSelf) PopulateResearch();
        RefreshDevHud();   // a finished Roads / Trade-Charter node may reveal the dev HUD chips
    }

    // ════════════════════════════════════════════════════════════════════════════
    // R5 — Research / tech-tree panel (3 tabs; opened from a built University)
    // ════════════════════════════════════════════════════════════════════════════

    static readonly ResearchTab[] ResearchTabs =
        { ResearchTab.Military, ResearchTab.Economy, ResearchTab.Development };

    void BuildResearchPanel()
    {
        var panel = NewPanel(_canvas.gameObject, "ResearchPanel",
            V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f),
            V2(0,0), V2(640,560), new Color(0.07f,0.10f,0.17f,0.97f));
        ParchmentTheme.StylePanel(panel, false);   // paper + ink keyline (NOT the ornate hero frame)
        _researchPanel = panel;

        var x = NewBtn(panel, "X", 18,
            V2(0,1), V2(0,1), V2(0,1), V2(10,-10), V2(30,30), new Color(0.40f,0.10f,0.10f));
        x.onClick.AddListener(() => _researchPanel.SetActive(false));

        _researchTitle = NewTxt(panel, "Research", 24, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-28), V2(560,32));

        _researchSlotsTxt = NewTxt(panel, "", 15, FontStyle.Normal, TextAnchor.MiddleCenter,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-60), V2(580,24));
        _researchSlotsTxt.color = ParchmentTheme.InkDim;

        // Tab strip (Military / Economy / Development) — active = Gilt, others = neutral.
        string[] labels = { "Military", "Economy", "Development" };
        const float tabW = 180f, tabGap = 8f;
        float startX = -(tabW * 1.5f + tabGap);   // 3 tabs centered
        for (int i = 0; i < 3; i++)
        {
            int ti = i;
            float tx = startX + i * (tabW + tabGap) + tabW * 0.5f;
            _researchTabBtns[i] = NewBtn(panel, labels[i], 16,
                V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(tx,-92), V2(tabW,32),
                new Color(0.20f,0.30f,0.45f));
            _researchTabBtns[i].onClick.AddListener(() => { _researchTab = ResearchTabs[ti]; PopulateResearch(); });
        }

        // Scrollable node area below the tab strip (top inset clears title+slots+tab row).
        _researchContent = MakeScroll(panel, 134f, 16f, 10f);
    }

    /// <summary>Open the tech tree (called from the University settlement row). No-op without a University.</summary>
    void OpenResearch()
    {
        if (_researchPanel == null) return;
        var gm = GameManager.Instance;
        if (gm == null || !gm.HasUniversity) return;
        PopulateResearch();
        if (!_researchPanel.activeSelf) PopIn(_researchPanel);
    }

    void PopulateResearch()
    {
        foreach (var go in _researchBodyGOs) if (go != null) Destroy(go);
        _researchBodyGOs.Clear();

        var gm = GameManager.Instance;
        if (gm == null) return;

        _researchTitle.text   = $"Research — University L{gm.UniversityLevel}";
        var r = gm.Research;
        string active = "";
        if (r.InProgress.Count > 0)
        {
            var names = new List<string>();
            foreach (var a in r.InProgress)
                names.Add($"{ResearchCatalog.Get(a.Id).DisplayName} {Mathf.CeilToInt(a.Remaining)}s");
            active = "Researching: " + string.Join(",  ", names) + "    ";
        }
        _researchSlotsTxt.text = $"{active}Slots: {r.InProgress.Count}/{r.ResearchSlots}";

        // Tab highlight — active tab = Gilt face, others neutral.
        for (int i = 0; i < 3; i++)
        {
            if (_researchTabBtns[i] == null) continue;
            bool on = ResearchTabs[i] == _researchTab;
            var col = on ? ParchmentTheme.Gilt : ParchmentTheme.PaperEdge;
            var img = _researchTabBtns[i].GetComponent<Image>();
            if (img != null) img.color = col;
            var cb = _researchTabBtns[i].colors;
            cb.normalColor = col; cb.highlightedColor = Color.Lerp(col, Color.white, 0.18f);
            _researchTabBtns[i].colors = cb;
        }

        float y = -6f;
        foreach (var node in ResearchCatalog.ByTab(_researchTab))
            y = AddResearchRow(node, y);

        var rt = _researchContent.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(0, Mathf.Max(10f, -y + 10f));
    }

    float AddResearchRow(ResearchNodeDef node, float y)
    {
        var gm = GameManager.Instance;
        string id = node.Id;
        bool done   = gm.Research.IsDone(id);
        var  act    = gm.Research.Find(id);

        // Header: name · effect tag.
        var head = NewTxt(_researchContent, $"{node.DisplayName}  ·  {node.ShortTag}", 16,
            FontStyle.Bold, TextAnchor.MiddleLeft, V2(0,1), V2(0,1), V2(0,1), V2(14, y), V2(600, 24));
        head.color = done ? ParchmentTheme.Forest : ParchmentTheme.InkPrimary;
        _researchBodyGOs.Add(head.gameObject);
        y -= 26f;

        // Description (dim).
        var desc = NewTxt(_researchContent, node.Description, 13, FontStyle.Normal, TextAnchor.MiddleLeft,
            V2(0,1), V2(0,1), V2(0,1), V2(16, y), V2(600, 20));
        desc.color = ParchmentTheme.InkDim;
        _researchBodyGOs.Add(desc.gameObject);
        y -= 24f;

        // State control row.
        if (done)
        {
            var t = NewTxt(_researchContent, "✓ Researched", 14, FontStyle.Bold, TextAnchor.MiddleLeft,
                V2(0,1), V2(0,1), V2(0,1), V2(16, y), V2(300, 22));
            t.color = ParchmentTheme.Forest;
            _researchBodyGOs.Add(t.gameObject);
            y -= 30f;
        }
        else if (act != null)
        {
            var t = NewTxt(_researchContent, $"Researching…  {Mathf.CeilToInt(act.Remaining)}s", 14,
                FontStyle.Bold, TextAnchor.MiddleLeft, V2(0,1), V2(0,1), V2(0,1), V2(16, y), V2(300, 22));
            t.color = ParchmentTheme.InkBody;
            _researchBodyGOs.Add(t.gameObject);
            // thin progress bar
            var bg = NewPanel(_researchContent, "RBarBg", V2(0,1), V2(0,1), V2(0,1),
                V2(320, y - 4), V2(260, 8), new Color(0,0,0,0.3f));
            var bgImg = bg.GetComponent<Image>(); if (bgImg != null) bgImg.color = ParchmentTheme.InsetDeep;
            _researchBodyGOs.Add(bg);
            float ratio = act.Total > 0f ? Mathf.Clamp01(1f - act.Remaining / act.Total) : 0f;
            var fill = NewPanel(_researchContent, "RBarFill", V2(0,1), V2(0,1), V2(0,1),
                V2(320, y - 4), V2(260 * ratio, 8), ParchmentTheme.Gilt);
            var fImg = fill.GetComponent<Image>(); if (fImg != null) fImg.color = ParchmentTheme.Gilt;
            _researchBodyGOs.Add(fill);
            y -= 30f;
        }
        else
        {
            gm.ResearchCost(id, out int g, out int m);
            string costStr = m > 0 ? $"{g}G  {m}M" : $"{g}G";
            bool can = gm.CanResearch(id);
            if (can)
            {
                var btn = NewBtn(_researchContent, $"Research   ({costStr})", 14,
                    V2(0,1), V2(0,1), V2(0,1), V2(16, y), V2(280, 28), ParchmentTheme.Forest);
                string id_ = id;
                btn.onClick.AddListener(() => { if (GameManager.Instance.CanResearch(id_)) GameManager.Instance.StartResearch(id_); });
                _researchBodyGOs.Add(btn.gameObject);
            }
            else
            {
                string reason = gm.ResearchBlockedReason(id);
                var btn = NewBtn(_researchContent, reason, 13,
                    V2(0,1), V2(0,1), V2(0,1), V2(16, y), V2(300, 28), new Color(0.30f,0.30f,0.30f));
                btn.interactable = false;
                _researchBodyGOs.Add(btn.gameObject);
            }
            y -= 32f;
        }

        // divider
        var dv = NewPanel(_researchContent, "RDiv", V2(0,1), V2(0,1), V2(0,1),
            V2(14, y), V2(600, 1), new Color(0.65f,0.52f,0.20f,0.4f));
        var dImg = dv.GetComponent<Image>(); if (dImg != null) dImg.color = new Color(ParchmentTheme.FrameKeyline.r, ParchmentTheme.FrameKeyline.g, ParchmentTheme.FrameKeyline.b, 0.35f);
        _researchBodyGOs.Add(dv);
        return y - 12f;
    }

    // ════════════════════════════════════════════════════════════════════════════
    // R5 Stage 2 — Development HUD: roads indicator + on-map resource exchange
    // ════════════════════════════════════════════════════════════════════════════

    // ROAD ON-MAP RENDERING NOTE: per-tile road meshes/overlays would mean a GameObject per owned hex
    // and a refresh on every ownership change, and risks regressing the carefully shared-material
    // territory rendering. Per the brief's allowance ("a simpler global indicator if per-tile rendering
    // is heavy"), roads are surfaced as a lightweight global HUD chip (zero per-tile cost) + the live
    // stat bonuses (faster army travel, road gold). It reads clearly and can't tank perf.
    void BuildDevHud()
    {
        // Roads chip — top-right, just under the resource window (hidden until a Roads node is researched).
        _roadChip = NewPanel(_canvas.gameObject, "RoadChip",
            V2(1,1), V2(1,1), V2(1,1), V2(-14,-150), V2(220,28), new Color(0,0,0,0.92f));
        AddPanelOutline(_roadChip, ParchmentTheme.FrameKeyline);
        _roadChipTxt = NewTxt(_roadChip, "Roads", 14, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0,0), V2(1,1), V2(0.5f,0.5f), V2(0,0), V2(0,0));
        _roadChip.SetActive(false);

        // Exchange icon button — opens the on-map resource exchange (hidden until dev_market is researched).
        _exchangeIconBtn = NewBtn(_canvas.gameObject, "Exchange", 14,
            V2(1,1), V2(1,1), V2(1,1), V2(-14,-184), V2(170,30), ParchmentTheme.Gilt);
        _exchangeIconBtn.onClick.AddListener(OpenExchange);
        _exchangeIconBtn.gameObject.SetActive(false);
    }

    void RefreshDevHud()
    {
        var gm = GameManager.Instance;
        if (gm == null) return;
        bool roads = gm.RoadTier > 0;
        if (_roadChip != null)
        {
            _roadChip.SetActive(roads);
            if (roads && _roadChipTxt != null)
            {
                int pct = Mathf.RoundToInt((gm.RoadMoveMult - 1f) * 100f);
                _roadChipTxt.text = $"Roads · Tier {gm.RoadTier}   +{pct}% move   +{GameManager.RoadGoldFor(gm.RoadTier)}g/t";
            }
        }
        if (_exchangeIconBtn != null)
            _exchangeIconBtn.gameObject.SetActive(gm.MarketUnlocked);
    }

    void BuildExchangePanel()
    {
        var panel = NewPanel(_canvas.gameObject, "ExchangePanel",
            V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f),
            V2(0,0), V2(440,360), new Color(0.07f,0.10f,0.17f,0.97f));
        ParchmentTheme.StylePanel(panel, false);
        _exchangePanel = panel;

        var x = NewBtn(panel, "X", 18,
            V2(0,1), V2(0,1), V2(0,1), V2(10,-10), V2(30,30), new Color(0.40f,0.10f,0.10f));
        x.onClick.AddListener(() => _exchangePanel.SetActive(false));

        NewTxt(panel, "Resource Exchange", 22, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-28), V2(380,30));
        var rate = NewTxt(panel, $"Rate  {GameManager.EXCHANGE_RATE} : 1", 14, FontStyle.Normal,
            TextAnchor.MiddleCenter, V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-56), V2(380,20));
        rate.color = ParchmentTheme.InkDim;

        // GIVE row — a clickable label cycling the source resource.
        NewTxt(panel, "Give", 15, FontStyle.Bold, TextAnchor.MiddleLeft,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(-150,-92), V2(80,30));
        var giveBtn = NewBtn(panel, "Gold", 15, V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f),
            V2(60,-92), V2(180,30), new Color(0.22f,0.34f,0.46f));
        _exchangeFromTxt = giveBtn.GetComponentInChildren<Text>();
        giveBtn.onClick.AddListener(() => { _exFrom = (_exFrom + 1) % 6; PopulateExchange(); });

        // RECEIVE row — a clickable label cycling the target resource.
        NewTxt(panel, "Receive", 15, FontStyle.Bold, TextAnchor.MiddleLeft,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(-150,-128), V2(80,30));
        var recvBtn = NewBtn(panel, "Food", 15, V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f),
            V2(60,-128), V2(180,30), new Color(0.22f,0.34f,0.46f));
        _exchangeToTxt = recvBtn.GetComponentInChildren<Text>();
        recvBtn.onClick.AddListener(() => { _exTo = (_exTo + 1) % 6; PopulateExchange(); });

        // AMOUNT row — −10 / value / +10 steppers + Max.
        var minus = NewBtn(panel, "−10", 16, V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f),
            V2(-150,-172), V2(56,32), new Color(0.30f,0.30f,0.30f));
        minus.onClick.AddListener(() => { _exAmt = Mathf.Max(0, _exAmt - 10); PopulateExchange(); });
        _exchangeAmtTxt = NewTxt(panel, "10", 20, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(-40,-172), V2(100,32));
        var plus = NewBtn(panel, "+10", 16, V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f),
            V2(70,-172), V2(56,32), new Color(0.30f,0.30f,0.30f));
        plus.onClick.AddListener(() => { _exAmt += 10; PopulateExchange(); });
        var maxBtn = NewBtn(panel, "Max", 15, V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f),
            V2(150,-172), V2(56,32), new Color(0.22f,0.34f,0.46f));
        maxBtn.onClick.AddListener(() =>
        {
            var g = GameManager.Instance;
            if (g != null) _exAmt = g.ExchangeMaxSpend(_exFrom);
            PopulateExchange();
        });

        // YIELD readout.
        _exchangeYieldTxt = NewTxt(panel, "", 16, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f), V2(0,-212), V2(380,26));

        // EXCHANGE confirm.
        _exchangeDoBtn = NewBtn(panel, "Exchange", 18, V2(0.5f,1f), V2(0.5f,1f), V2(0.5f,1f),
            V2(0,-256), V2(240,38), ParchmentTheme.Forest);
        _exchangeDoBtn.onClick.AddListener(() =>
        {
            var g = GameManager.Instance;
            if (g != null) g.DoExchange(_exFrom, _exTo, _exAmt);
            PopulateExchange();
        });

        panel.SetActive(false);
    }

    void OpenExchange()
    {
        var gm = GameManager.Instance;
        if (_exchangePanel == null || gm == null || !gm.MarketUnlocked) return;
        PopulateExchange();
        if (!_exchangePanel.activeSelf) PopIn(_exchangePanel);
    }

    void PopulateExchange()
    {
        var gm = GameManager.Instance;
        if (gm == null) return;
        if (_exchangeFromTxt != null) _exchangeFromTxt.text = s_resNames[_exFrom];
        if (_exchangeToTxt   != null) _exchangeToTxt.text   = s_resNames[_exTo];
        if (_exchangeAmtTxt  != null) _exchangeAmtTxt.text  = _exAmt.ToString();

        int yield = gm.ExchangeYield(_exFrom, _exTo, _exAmt);
        bool can  = gm.CanExchange(_exFrom, _exTo, _exAmt);
        if (_exchangeYieldTxt != null)
        {
            if (_exFrom == _exTo)
                { _exchangeYieldTxt.text = "Pick two different resources"; _exchangeYieldTxt.color = ParchmentTheme.InkDim; }
            else if (!can && gm.GetResourceAmount(_exFrom) < _exAmt)
                { _exchangeYieldTxt.text = $"Not enough {s_resNames[_exFrom]} (have {gm.GetResourceAmount(_exFrom)})"; _exchangeYieldTxt.color = ParchmentTheme.TextInk(new Color(0.95f,0.35f,0.30f)); }
            else
                { _exchangeYieldTxt.text = $"Receive  {yield}  {s_resNames[_exTo]}"; _exchangeYieldTxt.color = ParchmentTheme.InkPrimary; }
        }
        if (_exchangeDoBtn != null) _exchangeDoBtn.interactable = can;
    }

    void PopulateArmyMenu()
    {
        foreach (var go in _armyMenuBodyGOs) if (go != null) Destroy(go);
        _armyMenuBodyGOs.Clear();
        _recruitSliders.Clear();
        _recruitFields.Clear();
        _recruitPctTxts.Clear();
        _recruitCostTxts.Clear();
        _rowMen.Clear();
        _rowCeil.Clear();
        _capBarFill = null; _capBarTxt = null;

        var gm = GameManager.Instance;
        if (gm == null) return;

        // Highlight the active army-target toggle.
        for (int i = 0; i < gm.ArmySlots; i++)
        {
            if (_menuArmyBtns[i] == null) continue;
            var c = (i == _menuArmyIdx) ? ArmyActiveColors[i] : ArmyDimColors[i];
            var img = _menuArmyBtns[i].GetComponent<Image>(); if (img != null) img.color = c;
            var cb = _menuArmyBtns[i].colors; cb.normalColor = c;
            cb.highlightedColor = Color.Lerp(c, Color.white, 0.25f);
            _menuArmyBtns[i].colors = cb;
        }

        // Highlight the active RECRUIT/DISBAND mode toggle + retitle the commit button.
        TintModeBtn(_modeRecruitBtn, !_disbandMode, new Color(0.20f,0.34f,0.50f));
        TintModeBtn(_modeDisbandBtn,  _disbandMode, new Color(0.45f,0.22f,0.20f));
        if (_commitBtnLbl != null) _commitBtnLbl.text = _disbandMode ? "Disband" : "Train";
        if (_commitBtn != null)
        {
            var cimg = _commitBtn.GetComponent<Image>();
            if (cimg != null) cimg.color = _disbandMode ? new Color(0.45f,0.22f,0.20f) : new Color(0.20f,0.42f,0.22f);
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
            t.color = ParchmentTheme.TextInk(new Color(0.85f,0.6f,0.55f));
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

        const float colX = 290f, colW = 300f;
        float ry = -8f;

        // Mobilization budget bar — fielded + this-batch men vs the hard 8% MobilizableMen cap.
        const float capH = 24f;
        var capBg = NewPanel(_armyMenuContent, "CapBar",
            V2(0,1), V2(0,1), V2(0,1), V2(colX, ry), V2(colW, capH),
            new Color(0.10f,0.13f,0.20f,1f));
        // Darken to an inset trough so the gilt fill reads (override the paper bg).
        { var ci = capBg.GetComponent<Image>(); if (ci != null) { ci.sprite = null; ci.type = Image.Type.Simple; ci.color = ParchmentTheme.InsetDeep; } }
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
        _capBarFill.color = ParchmentTheme.Gilt; // parchment mobilization-bar fill
        _capBarFullW = colW - 4f;

        _capBarTxt = NewTxt(capBg, "", 13, FontStyle.Bold, TextAnchor.MiddleCenter,
            V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0.5f,0.5f), V2(0,0), V2(colW-8f, 20f));
        _capBarTxt.color = ParchmentTheme.TextInk(new Color(0.92f,0.94f,0.82f));

        ry -= capH + 12f;

        bool armyBusy = menuArmy != null && menuArmy.IsBusy;
        var sliderFill = new Color(0.32f,0.56f,0.84f,0.95f);
        foreach (var type in AllUnitTypes)
        {
            var cost = GameManager.CostOf(type);

            // Per-row independent ceiling + enabled/reason, branched by mode.
            int ceil; bool enabled; string reason;
            if (_disbandMode)
            {
                // DISBAND: rows show & SUBTRACT this army's current men of that type. Ceiling = current men.
                ceil   = CountInArmy(_menuArmyIdx, type);
                enabled = !armyBusy && ceil > 0;
                reason = armyBusy ? "army busy" : (ceil <= 0 ? "none in army" : null);
            }
            else
            {
                // RECRUIT: all R5 gates (barracks/cap/slots/mage/afford). Ceiling = afford (∩ mage pool);
                // the shared MEN-pool headroom is applied across rows in RecomputeRows (the structural fix).
                reason = "needs Barracks";
                bool canAny = best != null && gm.CanRecruit(best, type, _menuArmyIdx, out reason);
                int afford  = AffordableMenUI(cost);
                ceil = Mathf.Max(0, afford);
                if (type == UnitData.UnitType.Mage)
                    ceil = Mathf.Min(ceil, Mathf.Max(0, gm.MagePop - gm.MagePopUsed));
                enabled = canAny && ceil > 0;
            }
            _rowMen[type]  = 0;
            _rowCeil[type] = ceil;

            // Header: type name + per-man cost.
            var hd = NewTxt(_armyMenuContent, $"{type}    {CostStr(cost)}", 14, FontStyle.Bold,
                TextAnchor.MiddleLeft, V2(0,1), V2(0,1), V2(0,1), V2(colX, ry), V2(colW, 20f));
            hd.color = enabled ? ParchmentTheme.InkPrimary : ParchmentTheme.InkDim;   // dark ink on paper
            _armyMenuBodyGOs.Add(hd.gameObject);
            ry -= 24f;

            // Slider (left) + editable men field (right) — two-way bound via OnRowEdited.
            var captured = type;
            var sl = MakeSlider(_armyMenuContent, V2(0,1), V2(0,1), V2(colX, ry), V2(colW-72f, 32f),
                                0f, 1f, sliderFill,
                                v => OnRowEdited(captured, Mathf.RoundToInt(v)));
            sl.interactable = enabled;
            _recruitSliders[type] = sl;
            _armyMenuBodyGOs.Add(sl.gameObject);

            var fld = MakeNumberField(_armyMenuContent, V2(0,1), V2(0,1),
                                      V2(colX + colW - 64f, ry), V2(64f, 32f),
                                      s => OnRowEdited(captured, ParseMen(s)));
            fld.interactable = enabled;
            _recruitFields[type] = fld;
            _armyMenuBodyGOs.Add(fld.gameObject);
            ry -= 38f;

            // "(N% of pool)" readout (left) + live cost/refund preview (right).
            var pct = NewTxt(_armyMenuContent, "", 12, FontStyle.Normal, TextAnchor.MiddleLeft,
                V2(0,1), V2(0,1), V2(0,1), V2(colX, ry), V2(150f, 16f));
            pct.color = ParchmentTheme.TextInk(new Color(0.72f,0.80f,0.92f));
            _armyMenuBodyGOs.Add(pct.gameObject);
            _recruitPctTxts[type] = pct;

            var cst = NewTxt(_armyMenuContent, "", 12, FontStyle.Normal, TextAnchor.MiddleRight,
                V2(0,1), V2(0,1), V2(0,1), V2(colX + colW - 200f, ry), V2(200f, 16f));
            cst.color = ParchmentTheme.TextInk(new Color(0.82f,0.86f,0.66f));
            _armyMenuBodyGOs.Add(cst.gameObject);
            _recruitCostTxts[type] = cst;
            ry -= 18f;

            if (!enabled && !string.IsNullOrEmpty(reason))
            {
                var rs = NewTxt(_armyMenuContent, reason, 12, FontStyle.Italic, TextAnchor.MiddleLeft,
                    V2(0,1), V2(0,1), V2(0,1), V2(colX, ry+2f), V2(colW, 16f));
                rs.color = ParchmentTheme.TextInk(new Color(0.85f,0.55f,0.50f));
                _armyMenuBodyGOs.Add(rs.gameObject);
                ry -= 16f;
            }
            ry -= 8f;
        }

        // Initialise sliders' maxima, fields, %/cost readouts and the budget bar (rows start at 0).
        RecomputeRows(null);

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

    static int ParseMen(string s) =>
        int.TryParse(s, out var n) ? Mathf.Max(0, n) : 0;

    /// <summary>A row's slider OR men-field changed: set that row's canonical men and re-clamp every
    /// row against the shared MEN-pool headroom (RECRUIT) or its regiment size (DISBAND).</summary>
    void OnRowEdited(UnitData.UnitType type, int requested)
    {
        if (_recruitSliderGuard) return;
        if (!_rowMen.ContainsKey(type)) return;
        _rowMen[type] = Mathf.Max(0, requested);
        RecomputeRows(type);
    }

    /// <summary>THE structural fix. RECRUIT: a single pool budget = MobilizableMen − fielded; the total of
    /// all rows can never exceed it, so over-allocation across types is impossible without a re-clamp — each
    /// row's slider.maxValue = thatRowMen + (budget − Σ all rows). DISBAND: each row is independent, capped
    /// at its regiment's current men. Writes back both slider and field (guarded against re-entrancy) and
    /// refreshes the %/cost readouts + budget bar.</summary>
    void RecomputeRows(UnitData.UnitType? changed)
    {
        var gm = GameManager.Instance;
        if (gm == null) return;
        _recruitSliderGuard = true;

        // 1) Clamp every row to its own independent ceiling (afford/mage-pool, or regiment size in disband).
        foreach (var type in AllUnitTypes)
        {
            if (!_rowMen.ContainsKey(type)) continue;
            int ceil = _rowCeil.TryGetValue(type, out var cc) ? cc : 0;
            _rowMen[type] = Mathf.Clamp(_rowMen[type], 0, ceil);
        }

        int sum = 0;
        if (!_disbandMode)
        {
            // 2) Shared MEN-pool headroom: Σ(rows) ≤ batchCap = MobilizableMen − already-fielded men.
            int batchCap = Mathf.Max(0, gm.MobilizableMen - gm.TotalMenOwned());

            if (changed.HasValue && _rowMen.ContainsKey(changed.Value))
            {
                int sumOthers = 0;
                foreach (var t in AllUnitTypes)
                    if (t != changed.Value && _rowMen.ContainsKey(t)) sumOthers += _rowMen[t];
                _rowMen[changed.Value] = Mathf.Min(_rowMen[changed.Value], Mathf.Max(0, batchCap - sumOthers));
            }
            else
            {
                int acc = 0;   // initial/full rebuild: greedily clamp the total in type order
                foreach (var t in AllUnitTypes)
                    if (_rowMen.ContainsKey(t))
                    {
                        _rowMen[t] = Mathf.Min(_rowMen[t], Mathf.Max(0, batchCap - acc));
                        acc += _rowMen[t];
                    }
            }

            foreach (var t in AllUnitTypes) if (_rowMen.ContainsKey(t)) sum += _rowMen[t];
            int remaining = Mathf.Max(0, batchCap - sum);

            // 3) Per-row max = thisRowMen + shared remaining, ∩ independent ceiling → over-alloc impossible.
            foreach (var type in AllUnitTypes)
            {
                if (!_recruitSliders.ContainsKey(type)) continue;
                int ceil   = _rowCeil.TryGetValue(type, out var cc) ? cc : 0;
                int rowMax = Mathf.Min(ceil, _rowMen[type] + remaining);
                ApplyRow(type, rowMax);
            }
        }
        else
        {
            foreach (var type in AllUnitTypes)
            {
                if (!_recruitSliders.ContainsKey(type)) continue;
                int ceil = _rowCeil.TryGetValue(type, out var cc) ? cc : 0;   // = current regiment men
                ApplyRow(type, ceil);
            }
        }

        UpdateBudgetBar(sum);
        _recruitSliderGuard = false;
    }

    /// <summary>Writes one row's clamped men back to its slider + field, and refreshes its %/cost readouts.</summary>
    void ApplyRow(UnitData.UnitType type, int rowMax)
    {
        var gm = GameManager.Instance;
        int men = _rowMen.TryGetValue(type, out var m) ? m : 0;
        men = Mathf.Clamp(men, 0, Mathf.Max(0, rowMax));
        _rowMen[type] = men;

        if (_recruitSliders.TryGetValue(type, out var sl))
        {
            sl.maxValue = Mathf.Max(1f, rowMax);
            sl.value    = men;
        }
        if (_recruitFields.TryGetValue(type, out var fld))
            fld.text = men.ToString();

        if (_recruitPctTxts.TryGetValue(type, out var pct))
        {
            if (_disbandMode)
            {
                int reg = _rowCeil.TryGetValue(type, out var cc) ? cc : 0;
                int p   = reg > 0 ? Mathf.RoundToInt(men / (float)reg * 100f) : 0;
                pct.text = $"({p}% of regiment)";
            }
            else
            {
                int pool = gm != null ? gm.MobilizableMen : 0;
                int p    = pool > 0 ? Mathf.RoundToInt(men / (float)pool * 100f) : 0;
                pct.text = $"({p}% of pool)";
            }
        }

        if (_recruitCostTxts.TryGetValue(type, out var cst))
        {
            if (_disbandMode)
            {
                if (men <= 0) cst.text = "";
                else if (type == UnitData.UnitType.Mage) cst.text = "frees mage pop";
                else cst.text = $"refund ~{UINum.Fmt(Mathf.FloorToInt(men * 0.5f + 0.5f))} pop";
            }
            else
            {
                cst.text = men > 0 ? "Cost " + CostStr(ScaleCost(GameManager.CostOf(type), men)) : "";
            }
        }
    }

    static GameManager.RecruitCost ScaleCost(GameManager.RecruitCost c, int men) =>
        new GameManager.RecruitCost
        {
            Food = c.Food * men, Wood = c.Wood * men, Stone = c.Stone * men,
            Gold = c.Gold * men, Mana = c.Mana * men, Pop = c.Pop * men,
        };

    /// <summary>Top budget bar: RECRUIT shows fielded + this-batch vs the 8% cap (with men left);
    /// DISBAND shows how many of this army's men remain after the chosen subtractions.</summary>
    void UpdateBudgetBar(int batchSum)
    {
        var gm = GameManager.Instance;
        if (gm == null) return;

        float frac; string label;
        if (_disbandMode)
        {
            var army = gm.GetArmy(_menuArmyIdx);
            int armyMen = army != null ? army.TotalMen : 0;
            int disb = 0;
            foreach (var t in AllUnitTypes) if (_rowMen.ContainsKey(t)) disb += _rowMen[t];
            int remain = Mathf.Max(0, armyMen - disb);
            frac  = armyMen > 0 ? (float)remain / armyMen : 0f;
            label = $"Disbanding {UINum.Fmt(disb)}   ·   {UINum.Fmt(remain)} / {UINum.Fmt(armyMen)} remain";
        }
        else
        {
            int cap = gm.MobilizableMen, fielded = gm.TotalMenOwned();
            int used = Mathf.Min(cap, fielded + batchSum);
            frac  = cap > 0 ? (float)used / cap : 0f;
            label = $"Fielded {UINum.Fmt(fielded)}  +batch {UINum.Fmt(batchSum)}   ·   " +
                    $"{UINum.Fmt(used)} / {UINum.Fmt(cap)}  ({UINum.Fmt(Mathf.Max(0, cap - used))} left)";
        }

        if (_capBarFill != null)
        {
            var rt = _capBarFill.rectTransform;
            rt.sizeDelta = new Vector2(_capBarFullW * Mathf.Clamp01(frac), rt.sizeDelta.y);
        }
        if (_capBarTxt != null) _capBarTxt.text = label;
    }

    /// <summary>Commit button: RECRUIT trains every row's men via RecruitMen; DISBAND removes them via
    /// DisbandMen. Orders are snapshotted first, then we rebuild (rows reset to 0).</summary>
    void CommitArmyMenu()
    {
        var gm = GameManager.Instance;
        if (gm == null) return;

        var orders = new List<KeyValuePair<UnitData.UnitType,int>>();
        foreach (var t in AllUnitTypes)
            if (_rowMen.TryGetValue(t, out var men) && men > 0)
                orders.Add(new KeyValuePair<UnitData.UnitType,int>(t, men));

        foreach (var o in orders)
        {
            if (_disbandMode) gm.DisbandMen(_menuArmyIdx, o.Key, o.Value);
            else              gm.RecruitMen(_menuArmyIdx, o.Key, o.Value);
        }

        PopulateArmyMenu();   // rebuild → rows reset to 0, budget bar reflects new state
    }

    /// <summary>Active/inactive tint for the RECRUIT/DISBAND mode toggle buttons.</summary>
    void TintModeBtn(Button b, bool active, Color baseCol)
    {
        if (b == null) return;
        Color c = active ? Color.Lerp(baseCol, Color.white, 0.30f) : Color.Lerp(baseCol, Color.black, 0.28f);
        var img = b.GetComponent<Image>(); if (img != null) img.color = c;
        var cb = b.colors; cb.normalColor = c; cb.highlightedColor = Color.Lerp(c, Color.white, 0.22f);
        b.colors = cb;
    }

    /// <summary>Editable integer men field (legacy uGUI InputField), styled like the name input.</summary>
    InputField MakeNumberField(GameObject parent, Vector2 anc, Vector2 pivot, Vector2 pos, Vector2 size,
                               UnityEngine.Events.UnityAction<string> onEndEdit)
    {
        var bg = new GameObject("NumField");
        bg.transform.SetParent(parent.transform, false);
        Rt(bg, anc, anc, pivot, pos, size);
        var img = bg.AddComponent<Image>(); img.color = ParchmentTheme.Inset;   // recessed paper trough
        AddPanelOutline(bg, ParchmentTheme.FrameKeyline);

        var fld = bg.AddComponent<InputField>();
        fld.targetGraphic = img;
        var txt = SubTxt(bg, "0", 16, TextAnchor.MiddleCenter,
                         V2(0,0), V2(1,1), V2(0.5f,0.5f), V2(4,0), V2(-4,0));
        txt.color = ParchmentTheme.InkPrimary;   // dark ink on the light recessed trough
        fld.textComponent  = txt;
        fld.contentType    = InputField.ContentType.IntegerNumber;
        fld.characterLimit = 7;
        fld.text           = "0";
        fld.onEndEdit.AddListener(onEndEdit);
        return fld;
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
        bg.AddComponent<Image>().color = ParchmentTheme.InsetDeep; // parchment trough

        // Fill area + fill (slider drives fill's anchorMax.x by value)
        var fa = new GameObject("Fill Area"); fa.transform.SetParent(go.transform, false);
        var fart = fa.AddComponent<RectTransform>();
        fart.anchorMin = new Vector2(0,0.28f); fart.anchorMax = new Vector2(1,0.72f);
        fart.offsetMin = new Vector2(hpad,0); fart.offsetMax = new Vector2(-hpad,0);
        var fillGO = new GameObject("Fill"); fillGO.transform.SetParent(fa.transform, false);
        var fillrt = fillGO.AddComponent<RectTransform>();
        fillrt.anchorMin = new Vector2(0,0); fillrt.anchorMax = new Vector2(1,1);
        fillrt.offsetMin = Vector2.zero; fillrt.offsetMax = Vector2.zero; fillrt.sizeDelta = Vector2.zero;
        fillGO.AddComponent<Image>().color = ParchmentTheme.Gilt; // parchment fill accent

        // Handle slide area + handle (large, touch-friendly)
        var ha = new GameObject("Handle Slide Area"); ha.transform.SetParent(go.transform, false);
        var hart = ha.AddComponent<RectTransform>();
        hart.anchorMin = new Vector2(0,0); hart.anchorMax = new Vector2(1,1);
        hart.offsetMin = new Vector2(hpad,0); hart.offsetMax = new Vector2(-hpad,0);
        var handle = new GameObject("Handle"); handle.transform.SetParent(ha.transform, false);
        var hrt = handle.AddComponent<RectTransform>();
        hrt.sizeDelta = new Vector2(size.y, 0f);   // square handle, full height
        var hImg = handle.AddComponent<Image>(); hImg.color = ParchmentTheme.Walnut; // parchment handle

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
        var img = go.AddComponent<Image>();
        // Parchment theme: route panel backgrounds through the paper look. The
        // passed-in bgColor is now treated as an ALPHA hint (translucent navy
        // overlays stay translucent paper); the hue flips to parchment.
        var bg = ParchmentTheme.PaperBg;
        if (bg != null)
        {
            img.sprite = bg;
            img.type   = Image.Type.Simple;
        }
        img.color = new Color(ParchmentTheme.PaperFill.r, ParchmentTheme.PaperFill.g,
                              ParchmentTheme.PaperFill.b,
                              Mathf.Clamp(bgColor.a <= 0f ? 1f : Mathf.Max(bgColor.a, 0.90f), 0f, 1f));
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
        // Parchment theme: dark ink on light paper. Titles (size >= 20 or Bold)
        // use Cinzel + InkPrimary; body uses EB Garamond + InkBody.
        bool isTitle = fs >= 20 || style == FontStyle.Bold;
        t.text = text;
        t.font = isTitle ? ParchmentTheme.TitleFont : ParchmentTheme.BodyFont;
        t.fontSize = fs;
        t.fontStyle = style; t.alignment = align;
        t.color = isTitle ? ParchmentTheme.InkPrimary : ParchmentTheme.InkBody;
        var ol = go.AddComponent<Outline>();
        ol.effectColor    = new Color(ParchmentTheme.FrameKeyline.r, ParchmentTheme.FrameKeyline.g,
                                      ParchmentTheme.FrameKeyline.b, 0.25f);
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
        // Parchment theme: map the legacy accent hint to a parchment accent.
        var accent  = ParchmentTheme.ClassifyAccent(normalColor);
        var faceCol = ParchmentTheme.AccentFill(accent);
        var txtCol  = ParchmentTheme.AccentText(accent);
        var img = go.AddComponent<Image>(); img.color = faceCol;
        var paper = ParchmentTheme.PaperBg;
        if (paper != null) { img.sprite = paper; img.type = Image.Type.Simple; }
        var btn = go.AddComponent<Button>(); btn.targetGraphic = img;
        var cb  = btn.colors;
        cb.normalColor      = faceCol;
        cb.highlightedColor = Color.Lerp(faceCol, Color.white, 0.18f); // lighter / raised
        cb.pressedColor     = Color.Lerp(faceCol, Color.black, 0.22f);
        cb.disabledColor    = new Color(ParchmentTheme.Inset.r, ParchmentTheme.Inset.g,
                                        ParchmentTheme.Inset.b, 0.55f);
        cb.colorMultiplier  = 1f;
        btn.colors = cb;
        ParchmentTheme.AddKeyline(go, ParchmentTheme.FrameKeyline);

        var lgo = new GameObject("Lbl");
        lgo.transform.SetParent(go.transform, false);
        var lrt = lgo.AddComponent<RectTransform>();
        lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
        lrt.offsetMin = new Vector2(4, 2); lrt.offsetMax = new Vector2(-4, -2);
        var lt = lgo.AddComponent<Text>();
        lt.text = label;
        lt.font = (fs >= 20) ? ParchmentTheme.TitleFont : ParchmentTheme.BodyFont;
        lt.fontSize = fs;
        lt.alignment = TextAnchor.MiddleCenter; lt.color = txtCol;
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
        t.text = text;
        t.font = (fs >= 20) ? ParchmentTheme.TitleFont : ParchmentTheme.BodyFont;
        t.fontSize = fs;
        t.alignment = align;
        t.color = (fs >= 20) ? ParchmentTheme.InkPrimary : ParchmentTheme.InkBody;
        return t;
    }

    void AddPanelOutline(GameObject go, Color color)
    {
        // Parchment theme: ignore the legacy (usually bright-blue) hint and draw a
        // thin ink keyline instead.
        ParchmentTheme.AddKeyline(go, ParchmentTheme.FrameKeyline);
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
        _hoverLabel.color = ParchmentTheme.TextInk(new Color(0.92f,0.92f,0.78f));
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
        t.color = ParchmentTheme.TextInk(new Color(0.95f,0.90f,0.66f));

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
    // Army action buttons (Move / Camp / Occupy) — built into the left command strip
    // ════════════════════════════════════════════════════════════════════════════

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
        _confirmText.color = ParchmentTheme.TextInk(new Color(0.92f,0.92f,0.80f));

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
        // Idempotent: the icon sprites/textures never change, so reuse them across HUD rebuilds
        // (RebuildArmyHUD runs on each army-slot unlock) instead of leaking the previous natives.
        if (_icnMove != null) return;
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
