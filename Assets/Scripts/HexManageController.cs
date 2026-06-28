using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// R3 — drill-in "Develop" plot manager, rebuilt to the FIXED design
/// (docs/hex-building-management-design.md §1.4-1.9 + docs/P_CORE_R3_DESIGN.md).
///
/// On Enter the camera zooms onto ONE owned non-settlement large hex (CameraController.FocusHex),
/// its 7 inner small-hex plots fade in as faint separators, and a right-side parchment
/// MANAGEMENT MENU lists one BUILD ROW per StructureKind (icon + name + cost + build-time + green
/// Build button — §1.4/§1.5). Clicking a row's Build enters PLACEMENT MODE (§1.7): the empty plots
/// light up with a transparent BLUE pulsing marker (user override: blue, not the doc's green) and the
/// player clicks one to place → GameManager.StartStructure → that plot goes UnderConstruction. Esc /
/// the Cancel button / clicking off cancels placement with NO spend (spend happens only inside
/// StartStructure, on placement).
///
/// Built / under-construction plots render the real in-world building MESH via BuildingArt.BuildMesh
/// (§1.9). Clicking an under-construction plot opens a construction info popup with a progress bar +
/// Cancel Build (§1.8 / GameManager.CancelStructure). Clicking a built plot opens a read-only info
/// popup (name / icon / description, plus an in-place Upgrade where available).
///
/// REUSES: BuildingArt.GetIcon / BuildingArt.BuildMesh (icons + meshes — never recreated),
/// StructureCatalog (data), GameManager.CanBuildStructure/StartStructure/CanUpgradeStructure/
/// StartUpgradeStructure/CancelStructure, CameraController.FocusHex/RestoreView, HexTile slot API.
///
/// Interaction stays screen-space (7 plot click-targets positioned each frame at
/// Camera.WorldToScreenPoint(hex.SlotWorldPos(i))) — NOT per-sub-hex 3D colliders — per the locked
/// R3 decision; the in-world meshes/markers supply the visuals.
/// </summary>
public class HexManageController : MonoBehaviour
{
    public static HexManageController Instance { get; private set; }
    public static bool IsManaging { get; private set; }

    enum Mode { Browsing, Placing }

    // ── Runtime ────────────────────────────────────────────────────────────────
    private HexTile         _hex;
    private Camera          _cam;
    private CameraController _camCtrl;
    private GameObject      _canvasGO;
    private Font            _font;
    private bool            _exiting;
    private Mode            _mode = Mode.Browsing;
    private StructureKind   _placingKind = StructureKind.None;

    // Screen-space plot click-targets + their countdown labels (positioned each frame).
    private readonly GameObject[] _plotBtns   = new GameObject[HexTile.SLOT_COUNT];
    private readonly Text[]       _plotLabels = new Text[HexTile.SLOT_COUNT];

    // Faint sub-hex separators (fade in/out during the drill).
    private readonly List<GameObject> _separators = new List<GameObject>();
    private readonly List<Material>   _sepMats    = new List<Material>();

    // In-world building meshes (one per built / under-construction plot).
    private readonly GameObject[] _meshes = new GameObject[HexTile.SLOT_COUNT];

    // In-world BLUE pulsing placement markers (empty plots, only while placing).
    private readonly GameObject[] _markers    = new GameObject[HexTile.SLOT_COUNT];
    private readonly Material[]   _markerMats = new Material[HexTile.SLOT_COUNT];

    // Right-side management menu + its rows (for affordability refresh).
    private GameObject _menuPanel;
    private GameObject _menuContent;   // scroll content holding the collapsible groups
    private readonly List<MenuRow> _rows   = new List<MenuRow>();   // Build group rows
    private readonly List<UpRow>   _upRows = new List<UpRow>();     // Upgrade group rows
    private readonly Dictionary<string,bool> _menuCollapse = new Dictionary<string,bool>(); // group key → collapsed

    // Placement hint bar (shown only while placing).
    private GameObject _placingBar;

    // Left-side info popup (construction / built read-only).
    private GameObject _infoPopup;
    private int        _infoSlot = -1;
    private Image      _progressFill;
    private Text       _progressTxt;

    const float SEP_ALPHA = 0.30f;

    sealed class MenuRow
    {
        public StructureKind Kind;
        public Button BuildBtn;
        public Text   BuildLbl;
        public Text   CostTxt;
        public Image  Card;
    }

    sealed class UpRow
    {
        public int    Slot;
        public Button Btn;
        public Text   CostTxt;
    }

    // ── StructureKind → BuildingType art map (§ STEP 3 mapping) ───────────────────
    static BuildingType ArtType(StructureKind k) => k switch
    {
        StructureKind.Farm       => BuildingType.Farm,
        StructureKind.Lumberyard => BuildingType.Lumberyard,
        StructureKind.Mine       => BuildingType.Mine,
        StructureKind.Quarry     => BuildingType.Mine,   // R6 — reuse the Mine art/icon for the Quarry
        StructureKind.MagicTower => BuildingType.MageTower,
        StructureKind.Village    => BuildingType.Village,
        _                        => BuildingType.None,
    };

    // ── Entry / exit ─────────────────────────────────────────────────────────────

    public void Enter(HexTile hex)
    {
        if (hex == null || !hex.PlotsAvailable) return;
        if (IsManaging) Exit();                 // re-entrant safety
        Instance = this;
        _hex     = hex;
        _exiting = false;
        _mode    = Mode.Browsing;
        IsManaging = true;

        _cam     = Camera.main ?? Object.FindFirstObjectByType<Camera>();
        _camCtrl = _cam != null ? _cam.GetComponent<CameraController>() : null;
        if (_camCtrl != null) { _camCtrl.InputLocked = true; _camCtrl.FocusHex(hex, 6f, 0.5f); }

        _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")
             ?? Resources.GetBuiltinResource<Font>("Arial.ttf");

        SpawnSeparators();
        BuildCanvas();
        UpdatePlotVisuals();
        RefreshMenu();

        var gm = GameManager.Instance;
        if (gm != null)
        {
            gm.OnStructuresChanged += OnStructuresChanged;
            gm.OnResourcesChanged  += OnResourcesChanged;
        }

        StartCoroutine(FadeSeparators(0f, SEP_ALPHA, 0.5f));
    }

    public void Exit()
    {
        if (_exiting) return;
        _exiting = true;
        IsManaging = false;

        var gm = GameManager.Instance;
        if (gm != null)
        {
            gm.OnStructuresChanged -= OnStructuresChanged;
            gm.OnResourcesChanged  -= OnResourcesChanged;
        }

        if (_camCtrl != null) { _camCtrl.RestoreView(0.4f); _camCtrl.InputLocked = false; }

        ClearMarkers();
        for (int i = 0; i < _meshes.Length; i++) if (_meshes[i] != null) { Destroy(_meshes[i]); _meshes[i] = null; }
        foreach (var s in _separators) if (s != null) Destroy(s);
        _separators.Clear();
        _sepMats.Clear();
        if (_canvasGO != null) { Destroy(_canvasGO); _canvasGO = null; }
        _rows.Clear(); _upRows.Clear(); _menuCollapse.Clear();
        _menuPanel = null; _menuContent = null; _placingBar = null; _infoPopup = null; _infoSlot = -1;
        _progressFill = null; _progressTxt = null;
        _mode = Mode.Browsing; _placingKind = StructureKind.None;
        _hex = null;
        // Keep Instance + the GameObject alive for cheap reuse (ManagePlots re-enters).
    }

    void OnDestroy()
    {
        var gm = GameManager.Instance;
        if (gm != null)
        {
            gm.OnStructuresChanged -= OnStructuresChanged;
            gm.OnResourcesChanged  -= OnResourcesChanged;
        }
        if (Instance == this) Instance = null;
        IsManaging = false;
    }

    // ── Per-frame: reposition click-targets, pulse markers, handle exit/cancel ─────

    void LateUpdate()
    {
        if (!IsManaging || _hex == null || _cam == null) return;

        for (int i = 0; i < HexTile.SLOT_COUNT; i++)
        {
            var btn = _plotBtns[i];
            if (btn == null) continue;
            Vector3 sp = _cam.WorldToScreenPoint(_hex.SlotWorldPos(i, 0.1f));
            bool visible = sp.z > 0f;
            if (btn.activeSelf != visible) btn.SetActive(visible);
            if (visible) btn.GetComponent<RectTransform>().anchoredPosition = new Vector2(sp.x, sp.y);
        }

        UpdatePlotLabels();
        PulseMarkers();
        UpdateProgress();

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (_mode == Mode.Placing) ExitPlacement();
            else Exit();
            return;
        }

        // Click on empty terrain (not over any UI/plot target) cancels placement / popup / management.
        if (Input.GetMouseButtonDown(0) && !PointerOverUI())
        {
            if (_mode == Mode.Placing) ExitPlacement();
            else if (_infoPopup != null) CloseInfo();
            else Exit();
        }
    }

    static bool PointerOverUI() =>
        UnityEngine.EventSystems.EventSystem.current != null &&
        UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject();

    // ── Event refresh hooks ──────────────────────────────────────────────────────

    void OnStructuresChanged(HexTile hex)
    {
        if (hex != _hex) return;
        UpdatePlotVisuals();
        RebuildMenuBody();   // built/removed structures change which Upgrade rows exist
        if (_infoPopup != null && _infoSlot >= 0) ShowInfo(_infoSlot);   // rebuild open popup
    }

    void OnResourcesChanged(int f, int w, int s, int g, int m) => RefreshMenu();

    // ════════════════════════════════════════════════════════════════════════════
    //  Build flow — placement mode (§1.7)
    // ════════════════════════════════════════════════════════════════════════════

    void EnterPlacement(StructureKind kind)
    {
        if (_mode == Mode.Placing) return;
        if (FirstFreePlot() < 0) return;                 // no empty plots → don't enter
        var gm = GameManager.Instance;
        if (gm == null || !StructureCatalog.BuildableOn(kind, _hex.Biome, _hex.IsMountain)) return;

        _mode = Mode.Placing;
        _placingKind = kind;
        CloseInfo();
        if (_menuPanel  != null) _menuPanel.SetActive(false);
        if (_placingBar != null)
        {
            _placingBar.SetActive(true);
            var lbl = _placingBar.transform.Find("Hint/Lbl")?.GetComponent<Text>();
            if (lbl != null) lbl.text = $"Placing {StructureCatalog.DisplayName(kind)} — click a glowing plot   (Esc to cancel)";
        }
        SpawnPlacementMarkers();
    }

    void ConfirmPlacement(int slot)
    {
        var gm = GameManager.Instance;
        if (gm == null || !gm.CanBuildStructure(_hex, slot, _placingKind)) return;
        gm.StartStructure(_hex, slot, _placingKind);     // spend happens HERE, on placement only
        ExitPlacement();                                 // OnStructuresChanged rebuilds visuals
    }

    void ExitPlacement()
    {
        _mode = Mode.Browsing;
        _placingKind = StructureKind.None;
        ClearMarkers();
        if (_placingBar != null) _placingBar.SetActive(false);
        if (_menuPanel  != null) _menuPanel.SetActive(true);
        RefreshMenu();
    }

    void OnPlotClicked(int slot)
    {
        if (_mode == Mode.Placing)
        {
            if (_hex.GetSlot(slot) == null) ConfirmPlacement(slot);   // place on an empty plot
            return;
        }
        var s = _hex.GetSlot(slot);
        if (s == null) return;                       // empty plot in browse mode → nothing
        ShowInfo(slot);                              // built (read-only) or under-construction (cancel)
    }

    int FirstFreePlot()
    {
        for (int i = 0; i < HexTile.SLOT_COUNT; i++) if (_hex.GetSlot(i) == null) return i;
        return -1;
    }

    // ════════════════════════════════════════════════════════════════════════════
    //  In-world visuals — meshes (§1.9) + placement markers (§1.6, BLUE)
    // ════════════════════════════════════════════════════════════════════════════

    void UpdatePlotVisuals()
    {
        float ms = _hex.SubHexRadius * 1.6f;   // fit the legacy ~0.7-WU district art inside one plot
        for (int i = 0; i < HexTile.SLOT_COUNT; i++)
        {
            if (_meshes[i] != null) { Destroy(_meshes[i]); _meshes[i] = null; }
            var s = _hex.GetSlot(i);
            if (s == null) continue;

            var go = new GameObject($"PlotMesh_{i}");
            go.transform.SetParent(_hex.transform, false);
            go.transform.localPosition = _hex.SlotLocalPos(i, 0.05f);
            // Under-construction = reduced/scaffold look (squashed); built = full mesh.
            float yScale = s.State == SlotState.Built ? 1f : 0.45f;
            go.transform.localScale = new Vector3(ms, ms * yScale, ms);
            BuildingArt.BuildMesh(ArtType(s.Kind), go);   // REUSE the fixed procedural meshes
            _meshes[i] = go;
        }
        UpdatePlotLabels();
    }

    void UpdatePlotLabels()
    {
        for (int i = 0; i < HexTile.SLOT_COUNT; i++)
        {
            var lbl = _plotLabels[i];
            if (lbl == null) continue;
            var s = _hex.GetSlot(i);
            if (s != null && s.State == SlotState.UnderConstruction)
            {
                lbl.text  = $"{Mathf.CeilToInt(Mathf.Max(0f, s.TimeRemaining))}s";
                lbl.color = ParchmentTheme.TextInk(new Color(1f, 0.92f, 0.55f));
            }
            else lbl.text = "";
        }
    }

    void SpawnPlacementMarkers()
    {
        Mesh disc = MakeHexMesh(_hex.SubHexRadius * 0.86f);
        for (int i = 0; i < HexTile.SLOT_COUNT; i++)
        {
            if (_hex.GetSlot(i) != null) continue;     // only empty plots glow
            var go = new GameObject($"PlaceMarker_{i}");
            go.transform.SetParent(_hex.transform, false);
            go.transform.localPosition = _hex.SlotLocalPos(i, 0.12f);
            go.AddComponent<MeshFilter>().mesh = disc;
            var mat = MakeTransparentMat(new Color(0.25f, 0.55f, 1f, 0.45f));   // user override: BLUE
            go.AddComponent<MeshRenderer>().material = mat;
            _markers[i]    = go;
            _markerMats[i] = mat;
        }
    }

    void PulseMarkers()
    {
        if (_mode != Mode.Placing) return;
        float a = 0.30f + 0.30f * (0.5f + 0.5f * Mathf.Sin(Time.time * 4.5f));   // pulse 0.30..0.60
        for (int i = 0; i < _markerMats.Length; i++)
        {
            if (_markerMats[i] == null) continue;
            var c = _markerMats[i].color; c.a = a; _markerMats[i].color = c;
        }
    }

    void ClearMarkers()
    {
        for (int i = 0; i < _markers.Length; i++)
        {
            if (_markers[i] != null) Destroy(_markers[i]);
            _markers[i] = null; _markerMats[i] = null;
        }
    }

    // ── Separators (faint sub-hex tiles under the plots) ─────────────────────────

    void SpawnSeparators()
    {
        Mesh mesh = MakeHexMesh(_hex.SubHexRadius * 0.92f);
        for (int i = 0; i < HexTile.SLOT_COUNT; i++)
        {
            var go = new GameObject($"PlotSeparator_{i}");
            go.transform.SetParent(_hex.transform, false);
            go.transform.localPosition = _hex.SlotLocalPos(i, 0.08f);
            go.AddComponent<MeshFilter>().mesh = mesh;
            var mat = MakeTransparentMat(new Color(0.85f, 0.92f, 1f, 0f));
            go.AddComponent<MeshRenderer>().material = mat;
            _separators.Add(go);
            _sepMats.Add(mat);
        }
    }

    IEnumerator FadeSeparators(float from, float to, float dur)
    {
        float t = 0f;
        while (t < dur && IsManaging)
        {
            t += Time.deltaTime;
            float a = Mathf.Lerp(from, to, Mathf.Clamp01(t / dur));
            for (int i = 0; i < _sepMats.Count; i++)
            {
                if (_sepMats[i] == null) continue;
                var c = _sepMats[i].color; c.a = a; _sepMats[i].color = c;
            }
            yield return null;
        }
    }

    // ════════════════════════════════════════════════════════════════════════════
    //  Canvas + persistent UI
    // ════════════════════════════════════════════════════════════════════════════

    void BuildCanvas()
    {
        _canvasGO = new GameObject("HexManageCanvas");
        var canvas = _canvasGO.AddComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 250;
        _canvasGO.AddComponent<GraphicRaycaster>();
        // Constant-pixel canvas (no scaler) so plot anchoredPosition == WorldToScreenPoint pixels.

        // Header banner
        var hdr = MkPanel(_canvasGO, "Header", new Vector2(0,1), new Vector2(1,1), new Vector2(0.5f,1f),
                          new Vector2(0,-28f), new Vector2(0,56f), new Color(0.16f,0.12f,0.07f,0.82f));
        MkLabel(hdr, "DEVELOP DISTRICT — build structures on the 7 plots", 22, FontStyle.Bold,
                TextAnchor.MiddleCenter, new Color(0.94f,0.88f,0.70f));

        // Persistent Back button (bottom-left)
        var back = MkButton(_canvasGO, "◀  BACK", 20,
            new Vector2(0,0), new Vector2(0,0), new Vector2(0,0),
            new Vector2(24f,24f), new Vector2(170f,56f), new Color(0.30f,0.22f,0.14f));
        back.GetComponent<Button>().onClick.AddListener(Exit);

        // 7 transparent plot click-targets (repositioned each frame; in-world meshes/markers = visuals)
        for (int i = 0; i < HexTile.SLOT_COUNT; i++)
        {
            int slot = i;
            var go = MkButton(_canvasGO, "", 22,
                new Vector2(0,0), new Vector2(0,0), new Vector2(0.5f,0.5f),
                Vector2.zero, new Vector2(82f,82f), new Color(1f,1f,1f,0f));
            go.GetComponent<Button>().onClick.AddListener(() => OnPlotClicked(slot));
            _plotBtns[i]   = go;
            _plotLabels[i] = go.transform.GetChild(0).GetComponent<Text>();
        }

        BuildMenuPanel();
        BuildPlacingBar();
    }

    // ── Right-side parchment MANAGEMENT MENU (§1.4 / §1.5) ────────────────────────

    const float MENU_HEAD = 50f;
    const float MENU_BOTPAD = 12f;

    void BuildMenuPanel()
    {
        _menuPanel = MkPanel(_canvasGO, "ManageMenu", new Vector2(1,0.5f), new Vector2(1,0.5f),
            new Vector2(1,0.5f), new Vector2(-18f,0f), new Vector2(360f, 400f),
            new Color(0.86f,0.78f,0.62f,0.97f));                       // parchment
        AddOutline(_menuPanel, new Color(0.30f,0.20f,0.10f,0.85f));    // dark leather

        // Fixed header (stays put above the scroll area).
        MkLabel(MkRow(_menuPanel, -10f, MENU_HEAD - 8f), "MANAGEMENT", 22, FontStyle.Bold,
                TextAnchor.MiddleLeft, new Color(0.22f,0.15f,0.07f));

        // Scrollable body (collapsible Build / Upgrade groups).
        _menuContent = MkScroll(_menuPanel, MENU_HEAD + 4f, MENU_BOTPAD, 10f);
        RebuildMenuBody();
    }

    /// <summary>
    /// (Re)builds the menu body: a collapsible "Build" group (one row per buildable StructureKind)
    /// and, when the hex has built structures, a collapsible "Upgrade" group (one row per upgradable
    /// plot). Clamps the panel height to fit the screen; overflow scrolls.
    /// </summary>
    void RebuildMenuBody()
    {
        if (_menuContent == null || _hex == null) return;
        var children = new List<Transform>();
        foreach (Transform ch in _menuContent.transform) children.Add(ch);
        foreach (var ch in children) Destroy(ch.gameObject);
        _rows.Clear(); _upRows.Clear();

        const float rowH = 70f, gap = 8f;
        float y = -8f;

        // ── Build group ──
        y = AddMenuGroupHeader("build", "Build", y, out bool expBuild);
        if (expBuild)
        {
            var kinds = StructureCatalog.AllBuildableKinds;
            for (int k = 0; k < kinds.Count; k++) { y = AddBuildRow(kinds[k], y, rowH); y -= gap; }
        }

        // ── Upgrade group (existing built structures that can level up) ──
        var ups = new List<int>();
        for (int i = 0; i < HexTile.SLOT_COUNT; i++)
        {
            var s = _hex.GetSlot(i);
            if (s != null && s.State == SlotState.Built && s.Level < StructureCatalog.MaxLevel(s.Kind))
                ups.Add(i);
        }
        if (ups.Count > 0)
        {
            y = AddMenuGroupHeader("upgrade", "Upgrade", y, out bool expUp);
            if (expUp)
                foreach (int slot in ups) { y = AddUpgradeRow(slot, y, rowH); y -= gap; }
        }

        // Size content + clamp panel to fit the screen (constant-pixel canvas → use Screen.height).
        float contentH = -y + 8f;
        _menuContent.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, Mathf.Max(contentH, 10f));

        float maxViewport = Mathf.Max(180f, Screen.height - 160f) - MENU_HEAD - MENU_BOTPAD;
        float viewportH   = Mathf.Clamp(contentH, 80f, maxViewport);
        _menuPanel.GetComponent<RectTransform>().sizeDelta =
            new Vector2(360f, MENU_HEAD + viewportH + MENU_BOTPAD);

        RefreshMenu();
    }

    float AddMenuGroupHeader(string key, string title, float y, out bool expanded)
    {
        bool collapsed = _menuCollapse.TryGetValue(key, out var v) && v;
        expanded = !collapsed;
        string caret = collapsed ? "▶" : "▼";
        var go = MkButton(_menuContent, $"{caret}  {title}", 17,
            new Vector2(0,1), new Vector2(1,1), new Vector2(0.5f,1f),
            new Vector2(0, y), new Vector2(-8f, 32f), new Color(0.34f,0.24f,0.13f));
        var lbl = go.transform.GetChild(0).GetComponent<Text>();
        lbl.alignment = TextAnchor.MiddleLeft; lbl.color = ParchmentTheme.TextInk(new Color(0.96f,0.91f,0.78f));
        string k = key; bool was = collapsed;
        go.GetComponent<Button>().onClick.AddListener(() => { _menuCollapse[k] = !was; RebuildMenuBody(); });
        return y - 38f;
    }

    float AddBuildRow(StructureKind kind, float y, float rowH)
    {
        var d = StructureCatalog.Get(kind, 1);

        var card = MkPanel(_menuContent, "Row", new Vector2(0,1), new Vector2(1,1), new Vector2(0.5f,1f),
            new Vector2(0, y), new Vector2(-8f, rowH), new Color(0.92f,0.85f,0.70f,0.95f));

        var icon = new GameObject("Icon");
        icon.transform.SetParent(card.transform, false);
        var irt = icon.AddComponent<RectTransform>();
        irt.anchorMin = new Vector2(0,0.5f); irt.anchorMax = new Vector2(0,0.5f); irt.pivot = new Vector2(0,0.5f);
        irt.anchoredPosition = new Vector2(10f, 0f); irt.sizeDelta = new Vector2(48f,48f);
        var iimg = icon.AddComponent<Image>();
        iimg.sprite = BuildingArt.GetIcon(ArtType(kind));
        iimg.preserveAspect = true;

        var name = MkLabel(card, $"{d.DisplayName}", 17, FontStyle.Bold, TextAnchor.UpperLeft,
                           new Color(0.20f,0.14f,0.07f));
        name.rectTransform.offsetMin = new Vector2(66f, 34f);
        name.rectTransform.offsetMax = new Vector2(-96f, -6f);
        var tag = MkLabel(card, d.ShortTag, 12, FontStyle.Normal, TextAnchor.UpperLeft,
                          new Color(0.34f,0.26f,0.16f));
        tag.rectTransform.offsetMin = new Vector2(66f, 16f);
        tag.rectTransform.offsetMax = new Vector2(-96f, -32f);

        var cost = MkLabel(card, "", 12, FontStyle.Bold, TextAnchor.LowerLeft, new Color(0.30f,0.22f,0.12f));
        cost.rectTransform.offsetMin = new Vector2(66f, 4f);
        cost.rectTransform.offsetMax = new Vector2(-96f, -50f);

        var b = MkButton(card, "BUILD", 15,
            new Vector2(1,0.5f), new Vector2(1,0.5f), new Vector2(1,0.5f),
            new Vector2(-8f,0f), new Vector2(78f,50f), new Color(0.22f,0.46f,0.22f));
        var bk = kind;
        b.GetComponent<Button>().onClick.AddListener(() => EnterPlacement(bk));

        _rows.Add(new MenuRow { Kind = kind, BuildBtn = b.GetComponent<Button>(),
                                BuildLbl = b.transform.GetChild(0).GetComponent<Text>(),
                                CostTxt = cost, Card = card.GetComponent<Image>() });
        return y - rowH;
    }

    float AddUpgradeRow(int slot, float y, float rowH)
    {
        var s = _hex.GetSlot(slot);
        var d = StructureCatalog.Get(s.Kind, s.Level);

        var card = MkPanel(_menuContent, "UpRow", new Vector2(0,1), new Vector2(1,1), new Vector2(0.5f,1f),
            new Vector2(0, y), new Vector2(-8f, rowH), new Color(0.90f,0.83f,0.68f,0.95f));

        var icon = new GameObject("Icon");
        icon.transform.SetParent(card.transform, false);
        var irt = icon.AddComponent<RectTransform>();
        irt.anchorMin = new Vector2(0,0.5f); irt.anchorMax = new Vector2(0,0.5f); irt.pivot = new Vector2(0,0.5f);
        irt.anchoredPosition = new Vector2(10f, 0f); irt.sizeDelta = new Vector2(48f,48f);
        var iimg = icon.AddComponent<Image>();
        iimg.sprite = BuildingArt.GetIcon(ArtType(s.Kind));
        iimg.preserveAspect = true;

        var name = MkLabel(card, $"{d.DisplayName}  L{s.Level}", 16, FontStyle.Bold, TextAnchor.UpperLeft,
                           new Color(0.20f,0.14f,0.07f));
        name.rectTransform.offsetMin = new Vector2(66f, 34f);
        name.rectTransform.offsetMax = new Vector2(-96f, -6f);

        var cost = MkLabel(card, "", 12, FontStyle.Bold, TextAnchor.LowerLeft, new Color(0.30f,0.22f,0.12f));
        cost.rectTransform.offsetMin = new Vector2(66f, 6f);
        cost.rectTransform.offsetMax = new Vector2(-96f, -34f);

        var b = MkButton(card, "UPGRADE", 14,
            new Vector2(1,0.5f), new Vector2(1,0.5f), new Vector2(1,0.5f),
            new Vector2(-8f,0f), new Vector2(82f,50f), new Color(0.22f,0.46f,0.26f));
        int sl = slot;
        b.GetComponent<Button>().onClick.AddListener(() => GameManager.Instance?.StartUpgradeStructure(_hex, sl));

        _upRows.Add(new UpRow { Slot = slot, Btn = b.GetComponent<Button>(), CostTxt = cost });
        return y - rowH;
    }

    void RefreshMenu()
    {
        if (_hex == null) return;
        var gm = GameManager.Instance;
        int free = FirstFreePlot();

        foreach (var r in _rows)
        {
            var d       = StructureCatalog.Get(r.Kind, 1);
            bool biomeOk = StructureCatalog.BuildableOn(r.Kind, _hex.Biome, _hex.IsMountain);
            bool hasFree = free >= 0;
            bool afford  = gm != null && hasFree && gm.CanBuildStructure(_hex, free, r.Kind);
            bool enable  = biomeOk && hasFree && afford;

            r.BuildBtn.interactable = enable;
            r.BuildLbl.text = !biomeOk ? "N/A" : !hasFree ? "FULL" : "BUILD";

            if (!biomeOk)
            {
                r.CostTxt.text  = StructureCatalog.BiomeRequirement(r.Kind);
                r.CostTxt.color = new Color(0.62f,0.20f,0.14f);
            }
            else
            {
                r.CostTxt.text  = $"{CostStr(d)}   • {Mathf.RoundToInt(d.BuildSeconds)}s";
                r.CostTxt.color = afford || !hasFree ? new Color(0.30f,0.22f,0.12f) : new Color(0.72f,0.18f,0.12f);
            }
            r.Card.color = biomeOk ? new Color(0.92f,0.85f,0.70f,0.95f) : new Color(0.78f,0.74f,0.68f,0.92f);
        }

        foreach (var u in _upRows)
        {
            var s = _hex.GetSlot(u.Slot);
            if (s == null) continue;
            var next   = StructureCatalog.Get(s.Kind, s.Level + 1);
            bool canUp = gm != null && gm.CanUpgradeStructure(_hex, u.Slot);
            u.Btn.interactable = canUp;
            u.CostTxt.text  = $"→ L{s.Level + 1}   {CostStr(next)}";
            u.CostTxt.color = canUp ? new Color(0.30f,0.22f,0.12f) : new Color(0.72f,0.18f,0.12f);
        }
    }

    // Vertical ScrollRect inside `panel`, below `topInset` px; returns the Content GameObject.
    GameObject MkScroll(GameObject panel, float topInset, float botInset, float sidePad)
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
        sr.scrollSensitivity = 30f;
        return cGO;
    }

    // ── Placement hint bar (§1.7) ─────────────────────────────────────────────────

    void BuildPlacingBar()
    {
        _placingBar = MkPanel(_canvasGO, "PlacingBar", new Vector2(0.5f,0), new Vector2(0.5f,0),
            new Vector2(0.5f,0), new Vector2(0f,96f), new Vector2(720f,60f), new Color(0.10f,0.16f,0.28f,0.92f));
        AddOutline(_placingBar, new Color(0.30f,0.55f,1f,0.8f));

        var hint = MkPanel(_placingBar, "Hint", new Vector2(0,0), new Vector2(1,1), new Vector2(0,0.5f),
            Vector2.zero, Vector2.zero, new Color(0,0,0,0));
        var hr = hint.GetComponent<RectTransform>();
        hr.anchorMin = new Vector2(0,0); hr.anchorMax = new Vector2(1,1);
        hr.offsetMin = new Vector2(12f,0f); hr.offsetMax = new Vector2(-140f,0f);
        MkLabel(hint, "Placing… click a glowing plot   (Esc to cancel)", 16, FontStyle.Bold,
                TextAnchor.MiddleLeft, new Color(0.85f,0.92f,1f));

        var cancel = MkButton(_placingBar, "CANCEL", 15,
            new Vector2(1,0.5f), new Vector2(1,0.5f), new Vector2(1,0.5f),
            new Vector2(-8f,0f), new Vector2(118f,44f), new Color(0.42f,0.16f,0.14f));
        cancel.GetComponent<Button>().onClick.AddListener(ExitPlacement);

        _placingBar.SetActive(false);
    }

    // ════════════════════════════════════════════════════════════════════════════
    //  Left-side info popup (§1.8) — construction (cancel) OR built (read-only)
    // ════════════════════════════════════════════════════════════════════════════

    void ShowInfo(int slot)
    {
        CloseInfo();
        var s = _hex.GetSlot(slot);
        if (s == null) return;
        _infoSlot = slot;

        _infoPopup = MkPanel(_canvasGO, "PlotInfo", new Vector2(0,0.5f), new Vector2(0,0.5f),
            new Vector2(0,0.5f), new Vector2(18f,0f), new Vector2(300f,320f), new Color(0.86f,0.78f,0.62f,0.97f));
        AddOutline(_infoPopup, new Color(0.30f,0.20f,0.10f,0.85f));

        var x = MkButton(_infoPopup, "✕", 16,
            new Vector2(1,1), new Vector2(1,1), new Vector2(1,1),
            new Vector2(-8f,-8f), new Vector2(30f,30f), new Color(0.42f,0.18f,0.14f));
        x.GetComponent<Button>().onClick.AddListener(CloseInfo);

        var d    = StructureCatalog.Get(s.Kind, s.Level);
        int maxL = StructureCatalog.MaxLevel(s.Kind);

        // Icon (REUSE BuildingArt.GetIcon)
        var icon = new GameObject("Icon");
        icon.transform.SetParent(_infoPopup.transform, false);
        var irt = icon.AddComponent<RectTransform>();
        irt.anchorMin = new Vector2(0,1); irt.anchorMax = new Vector2(0,1); irt.pivot = new Vector2(0,1);
        irt.anchoredPosition = new Vector2(14f,-12f); irt.sizeDelta = new Vector2(56f,56f);
        var iimg = icon.AddComponent<Image>();
        iimg.sprite = BuildingArt.GetIcon(ArtType(s.Kind));
        iimg.preserveAspect = true;

        var title = MkLabel(_infoPopup, $"{d.DisplayName}  L{s.Level}/{maxL}", 18, FontStyle.Bold,
                            TextAnchor.UpperLeft, new Color(0.20f,0.14f,0.07f));
        title.rectTransform.offsetMin = new Vector2(78f, 0f);
        title.rectTransform.offsetMax = new Vector2(-40f, -22f);

        var desc = MkLabel(MkRow(_infoPopup, -76f, 70f), d.Description, 13, FontStyle.Normal,
                           TextAnchor.UpperLeft, new Color(0.32f,0.24f,0.15f));
        desc.rectTransform.offsetMin = new Vector2(14f, -70f);
        desc.rectTransform.offsetMax = new Vector2(-14f, 0f);

        if (s.State == SlotState.UnderConstruction)
        {
            // Progress bar (bg + green fill) + countdown
            var barBg = MkPanel(_infoPopup, "BarBg", new Vector2(0.5f,0.5f), new Vector2(0.5f,0.5f),
                new Vector2(0.5f,0.5f), new Vector2(0f,-6f), new Vector2(256f,24f), new Color(0.20f,0.16f,0.10f,0.9f));
            var fillGO = MkPanel(barBg, "Fill", new Vector2(0,0), new Vector2(0,1), new Vector2(0,0.5f),
                new Vector2(0f,0f), new Vector2(0f,0f), new Color(0.30f,0.65f,0.30f));
            _progressFill = fillGO.GetComponent<Image>();
            _progressTxt  = MkLabel(barBg, "", 13, FontStyle.Bold, TextAnchor.MiddleCenter, ParchmentTheme.InkPrimary);

            var cancel = MkButton(_infoPopup, "CANCEL BUILD", 15,
                new Vector2(0.5f,0), new Vector2(0.5f,0), new Vector2(0.5f,0),
                new Vector2(0f,18f), new Vector2(200f,46f), new Color(0.46f,0.16f,0.14f));
            int sl = slot;
            cancel.GetComponent<Button>().onClick.AddListener(() =>
            {
                GameManager.Instance?.CancelStructure(_hex, sl);
                CloseInfo();
            });
            UpdateProgress();
        }
        else
        {
            // Built: read-only info (+ in-place upgrade where available — R3 "upgradable in place")
            _progressFill = null; _progressTxt = null;
            var gm = GameManager.Instance;
            if (s.Level < maxL)
            {
                var next   = StructureCatalog.Get(s.Kind, s.Level + 1);
                bool canUp = gm != null && gm.CanUpgradeStructure(_hex, slot);
                var lbl = MkLabel(MkRow(_infoPopup, -154f, 22f), $"Next L{s.Level + 1}: {next.ShortTag}", 12,
                                  FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.32f,0.24f,0.15f));
                lbl.rectTransform.offsetMin = new Vector2(14f, 0f); lbl.rectTransform.offsetMax = new Vector2(-14f, 0f);
                var c2 = MkLabel(MkRow(_infoPopup, -176f, 22f), "Cost: " + CostStr(next), 12,
                                 FontStyle.Bold, TextAnchor.MiddleLeft,
                                 canUp ? new Color(0.30f,0.22f,0.12f) : new Color(0.72f,0.18f,0.12f));
                c2.rectTransform.offsetMin = new Vector2(14f, 0f); c2.rectTransform.offsetMax = new Vector2(-14f, 0f);

                var up = MkButton(_infoPopup, "UPGRADE", 15,
                    new Vector2(0.5f,0), new Vector2(0.5f,0), new Vector2(0.5f,0),
                    new Vector2(0f,18f), new Vector2(180f,46f),
                    canUp ? new Color(0.22f,0.46f,0.26f) : new Color(0.40f,0.40f,0.38f));
                up.GetComponent<Button>().interactable = canUp;
                int sl = slot;
                up.GetComponent<Button>().onClick.AddListener(() => GameManager.Instance?.StartUpgradeStructure(_hex, sl));
            }
            else
            {
                MkLabel(MkRow(_infoPopup, -160f, 24f), "Fully upgraded.", 14, FontStyle.Italic,
                        TextAnchor.MiddleCenter, new Color(0.30f,0.40f,0.22f));
            }
        }
    }

    void UpdateProgress()
    {
        if (_progressFill == null || _infoSlot < 0) return;
        var s = _hex.GetSlot(_infoSlot);
        if (s == null || s.State != SlotState.UnderConstruction) return;
        float total = Mathf.Max(0.01f, s.BuildDuration);
        float done  = Mathf.Clamp01(1f - s.TimeRemaining / total);
        var rt = _progressFill.rectTransform;
        rt.anchorMin = new Vector2(0,0); rt.anchorMax = new Vector2(done,1);
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        if (_progressTxt != null) _progressTxt.text = $"{Mathf.CeilToInt(Mathf.Max(0f, s.TimeRemaining))}s";
    }

    void CloseInfo()
    {
        if (_infoPopup != null) Destroy(_infoPopup);
        _infoPopup = null; _infoSlot = -1; _progressFill = null; _progressTxt = null;
    }

    static string CostStr(StructureLevelDef d)
    {
        var parts = new List<string>();
        if (d.CostFood  > 0) parts.Add($"{UINum.Fmt(d.CostFood)}F");
        if (d.CostWood  > 0) parts.Add($"{UINum.Fmt(d.CostWood)}W");
        if (d.CostStone > 0) parts.Add($"{UINum.Fmt(d.CostStone)}S");
        if (d.CostGold  > 0) parts.Add($"{UINum.Fmt(d.CostGold)}G");
        if (d.CostMana  > 0) parts.Add($"{UINum.Fmt(d.CostMana)}M");
        return parts.Count == 0 ? "free" : string.Join(" ", parts);
    }

    // ── UI helpers ───────────────────────────────────────────────────────────────

    GameObject MkPanel(GameObject parent, string name, Vector2 aMin, Vector2 aMax, Vector2 pivot,
                       Vector2 pos, Vector2 size, Color col)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent.transform, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = aMin; rt.anchorMax = aMax; rt.pivot = pivot;
        rt.anchoredPosition = pos; rt.sizeDelta = size;
        var pimg = go.AddComponent<Image>();
        // Parchment theme: paper background; legacy navy `col` becomes an alpha hint.
        var pbg = ParchmentTheme.PaperBg;
        if (pbg != null) { pimg.sprite = pbg; pimg.type = Image.Type.Simple; }
        pimg.color = new Color(ParchmentTheme.PaperFill.r, ParchmentTheme.PaperFill.g,
                               ParchmentTheme.PaperFill.b,
                               col.a <= 0f ? 1f : Mathf.Max(col.a, 0.90f));
        return go;
    }

    GameObject MkRow(GameObject parent, float y, float h)
    {
        var go = new GameObject("Row");
        go.transform.SetParent(parent.transform, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = new Vector2(0,1); rt.anchorMax = new Vector2(1,1); rt.pivot = new Vector2(0.5f,1f);
        rt.anchoredPosition = new Vector2(0, y); rt.sizeDelta = new Vector2(-24f, h);
        return go;
    }

    GameObject MkButton(GameObject parent, string label, int fs,
                        Vector2 aMin, Vector2 aMax, Vector2 pivot,
                        Vector2 pos, Vector2 size, Color bg)
    {
        var go = new GameObject((string.IsNullOrEmpty(label) ? "Plot" : label) + "Btn");
        go.transform.SetParent(parent.transform, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = aMin; rt.anchorMax = aMax; rt.pivot = pivot;
        rt.anchoredPosition = pos; rt.sizeDelta = size;
        // Parchment theme: map legacy button colour to a parchment accent.
        var accent  = ParchmentTheme.ClassifyAccent(bg);
        var faceCol = ParchmentTheme.AccentFill(accent);
        var txtCol  = ParchmentTheme.AccentText(accent);
        var img = go.AddComponent<Image>(); img.color = faceCol;
        var paper = ParchmentTheme.PaperBg;
        if (paper != null) { img.sprite = paper; img.type = Image.Type.Simple; }
        var btn = go.AddComponent<Button>(); btn.targetGraphic = img;
        var cb = btn.colors;
        cb.normalColor      = faceCol;
        cb.highlightedColor = Color.Lerp(faceCol, Color.white, 0.18f);
        cb.pressedColor     = Color.Lerp(faceCol, Color.black, 0.22f);
        cb.disabledColor    = new Color(ParchmentTheme.Inset.r, ParchmentTheme.Inset.g,
                                        ParchmentTheme.Inset.b, 0.6f);
        btn.colors = cb;
        ParchmentTheme.AddKeyline(go, ParchmentTheme.FrameKeyline);

        var lgo = new GameObject("Lbl");
        lgo.transform.SetParent(go.transform, false);
        var lrt = lgo.AddComponent<RectTransform>();
        lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
        lrt.offsetMin = new Vector2(2,2); lrt.offsetMax = new Vector2(-2,-2);
        var t = lgo.AddComponent<Text>();
        t.text = label;
        t.font = (fs >= 20) ? ParchmentTheme.TitleFont : ParchmentTheme.BodyFont;
        t.fontSize = fs; t.fontStyle = FontStyle.Bold;
        t.alignment = TextAnchor.MiddleCenter; t.color = txtCol;
        t.raycastTarget = false;
        return go;
    }

    Text MkLabel(GameObject parent, string text, int fs, FontStyle style, TextAnchor anchor, Color col)
    {
        var go = new GameObject("Lbl");
        go.transform.SetParent(parent.transform, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(8,0); rt.offsetMax = new Vector2(-8,0);
        var t = go.AddComponent<Text>();
        t.text = text;
        t.font = (fs >= 20 || style == FontStyle.Bold) ? ParchmentTheme.TitleFont : ParchmentTheme.BodyFont;
        t.fontSize = fs; t.fontStyle = style;
        // Parchment theme: flip legacy light text to readable ink (semantic accents preserved).
        t.alignment = anchor; t.color = ParchmentTheme.TextInk(col);
        t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        return t;
    }

    static void AddOutline(GameObject go, Color col)
    {
        // Parchment theme: thin ink keyline instead of the legacy bright outline.
        ParchmentTheme.AddKeyline(go, ParchmentTheme.FrameKeyline);
    }

    // ── Geometry / material ──────────────────────────────────────────────────────

    static Mesh MakeHexMesh(float radius)
    {
        var v = new Vector3[7];
        v[0] = Vector3.zero;
        for (int i = 0; i < 6; i++)
        {
            float a = Mathf.Deg2Rad * (90f - 60f * i);
            v[i + 1] = new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
        }
        var m = new Mesh();
        m.vertices  = v;
        m.triangles = new int[] { 0,1,2, 0,2,3, 0,3,4, 0,4,5, 0,5,6, 0,6,1 };
        m.RecalculateNormals();
        return m;
    }

    static Material MakeTransparentMat(Color c)
    {
        var sh = Shader.Find("Sprites/Default")
              ?? Shader.Find("Unlit/Transparent")
              ?? Shader.Find("Unlit/Color")
              ?? Shader.Find("Standard");
        return new Material(sh) { color = c };
    }
}
