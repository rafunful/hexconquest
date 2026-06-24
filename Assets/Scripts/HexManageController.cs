using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// R3 — drill-in plot manager. Singleton MonoBehaviour (like TerritoryInspector) that, while active,
/// zooms the main camera onto ONE owned non-settlement large hex, shows its 7 inner small-hex plots
/// as faint separator hexes, and overlays a 2D screen-space panel of 7 plot buttons positioned each
/// frame at Camera.main.WorldToScreenPoint(hex.SlotWorldPos(i)).
///
/// Empty plot → a mini build-chooser (all StructureKind, off-biome/unaffordable shown disabled with a
/// reason). Built plot → an info/upgrade panel. Exit via ESC, a persistent Back button, or a click
/// outside the UI. Interaction is screen-space (NOT per-sub-hex 3D colliders) — see P_CORE_R3_DESIGN.
/// </summary>
public class HexManageController : MonoBehaviour
{
    public static HexManageController Instance { get; private set; }
    public static bool IsManaging { get; private set; }

    // ── Runtime ────────────────────────────────────────────────────────────────
    private HexTile     _hex;
    private Camera      _cam;
    private CameraController _camCtrl;
    private GameObject  _canvasGO;
    private Font        _font;
    private bool        _exiting;

    private readonly GameObject[] _plotBtns   = new GameObject[HexTile.SLOT_COUNT];
    private readonly Text[]       _plotLabels = new Text[HexTile.SLOT_COUNT];
    private readonly List<GameObject> _separators = new List<GameObject>();
    private readonly List<Material>   _sepMats    = new List<Material>();

    private GameObject _detailGO;     // build-chooser / upgrade sub-panel (rebuilt on demand)
    private int        _detailSlot = -1;

    const float SEP_ALPHA = 0.30f;

    // ── Entry / exit ─────────────────────────────────────────────────────────────

    public void Enter(HexTile hex)
    {
        if (hex == null || !hex.PlotsAvailable) return;
        if (IsManaging) Exit();                 // re-entrant safety
        Instance = this;
        _hex     = hex;
        _exiting = false;
        IsManaging = true;

        _cam     = Camera.main ?? Object.FindFirstObjectByType<Camera>();
        _camCtrl = _cam != null ? _cam.GetComponent<CameraController>() : null;
        if (_camCtrl != null) _camCtrl.InputLocked = true;
        if (_camCtrl != null) _camCtrl.FocusHex(hex, 6f, 0.5f);

        _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")
             ?? Resources.GetBuiltinResource<Font>("Arial.ttf");

        SpawnSeparators();
        BuildCanvas();
        UpdatePlotVisuals();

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

        if (_camCtrl != null)
        {
            _camCtrl.RestoreView(0.4f);
            _camCtrl.InputLocked = false;
        }

        foreach (var s in _separators) if (s != null) Destroy(s);
        _separators.Clear();
        _sepMats.Clear();
        if (_canvasGO != null) { Destroy(_canvasGO); _canvasGO = null; }
        _detailGO = null; _detailSlot = -1;
        _hex = null;
        // Keep Instance + the GameObject alive for cheap reuse (ManagePlots re-enters); the
        // singleton is reset only in OnDestroy. Avoids orphaning an empty GameObject per drill-in.
    }

    void OnDestroy()
    {
        // Defensive: if destroyed while still managing (e.g. scene unload), don't leave dangling
        // delegates pointing at this dead MonoBehaviour on the (longer-lived) GameManager.
        var gm = GameManager.Instance;
        if (gm != null)
        {
            gm.OnStructuresChanged -= OnStructuresChanged;
            gm.OnResourcesChanged  -= OnResourcesChanged;
        }
        if (Instance == this) Instance = null;
        IsManaging = false;
    }

    // ── Per-frame: reposition the screen-space plot buttons + handle exit input ───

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
            if (visible)
                btn.GetComponent<RectTransform>().anchoredPosition = new Vector2(sp.x, sp.y);
        }

        // live build-countdown labels
        UpdatePlotLabels();

        if (Input.GetKeyDown(KeyCode.Escape)) { Exit(); return; }

        // click outside any UI → close the sub-panel if open, else exit management
        if (Input.GetMouseButtonDown(0) && !PointerOverUI())
        {
            if (_detailGO != null) CloseDetail();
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
        if (_detailGO != null && _detailSlot >= 0) OpenSlot(_detailSlot);   // rebuild open panel
    }

    void OnResourcesChanged(int f, int w, int s, int g, int m)
    {
        if (_detailGO != null && _detailSlot >= 0) OpenSlot(_detailSlot);   // refresh affordability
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
            var mr  = go.AddComponent<MeshRenderer>();
            var mat = MakeTransparentMat(new Color(0.85f, 0.92f, 1f, 0f));
            mr.material = mat;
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

    // ── Canvas + persistent UI ───────────────────────────────────────────────────

    void BuildCanvas()
    {
        _canvasGO = new GameObject("HexManageCanvas");
        var canvas = _canvasGO.AddComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 250;
        // Constant-pixel canvas (no scaler) so anchoredPosition == WorldToScreenPoint pixels.
        _canvasGO.AddComponent<GraphicRaycaster>();

        // Header
        var hdr = MkPanel(_canvasGO, "Header", new Vector2(0,1), new Vector2(1,1), new Vector2(0.5f,1f),
                          new Vector2(0,-30f), new Vector2(0,60f), new Color(0,0,0,0.6f));
        MkLabel(hdr, "DEVELOP PLOTS — click a plot to build", 22, FontStyle.Bold,
                TextAnchor.MiddleCenter, new Color(0.85f,0.92f,1f));

        // Persistent Back button (bottom-left)
        var back = MkButton(_canvasGO, "◀  BACK", 20,
            new Vector2(0,0), new Vector2(0,0), new Vector2(0,0),
            new Vector2(24f,24f), new Vector2(170f,56f), new Color(0.22f,0.22f,0.30f));
        back.GetComponent<Button>().onClick.AddListener(Exit);

        // 7 plot buttons (positioned each frame in LateUpdate)
        for (int i = 0; i < HexTile.SLOT_COUNT; i++)
        {
            int slot = i;
            var go = MkButton(_canvasGO, "+", 26,
                new Vector2(0,0), new Vector2(0,0), new Vector2(0.5f,0.5f),
                Vector2.zero, new Vector2(72f,72f), new Color(0.16f,0.22f,0.30f,0.92f));
            go.GetComponent<Button>().onClick.AddListener(() => OpenSlot(slot));
            _plotBtns[i]   = go;
            _plotLabels[i] = go.transform.GetChild(0).GetComponent<Text>();
        }
    }

    void UpdatePlotVisuals()
    {
        for (int i = 0; i < HexTile.SLOT_COUNT; i++)
        {
            var btn = _plotBtns[i];
            if (btn == null) continue;
            var img = btn.GetComponent<Image>();
            var s   = _hex.GetSlot(i);
            if (s == null)
                img.color = new Color(0.16f,0.22f,0.30f,0.92f);          // empty plot
            else if (s.State == SlotState.Built)
                img.color = new Color(0.18f,0.34f,0.20f,0.95f);          // built (green)
            else
                img.color = new Color(0.40f,0.34f,0.16f,0.95f);          // under construction (amber)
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
            if (s == null)                          lbl.text = "+";
            else if (s.State == SlotState.Built)    lbl.text = $"{StructureCatalog.DisplayName(s.Kind)}\nL{s.Level}";
            else                                    lbl.text = $"{Mathf.CeilToInt(Mathf.Max(0f, s.TimeRemaining))}s";
        }
    }

    // ── Plot detail panel (build chooser OR upgrade) ─────────────────────────────

    void OpenSlot(int slot)
    {
        CloseDetail();
        _detailSlot = slot;
        var hex = _hex;
        var existing = hex.GetSlot(slot);

        // Panel anchored centre.
        _detailGO = MkPanel(_canvasGO, "PlotDetail", new Vector2(0.5f,0.5f), new Vector2(0.5f,0.5f),
            new Vector2(0.5f,0.5f), Vector2.zero, new Vector2(420f, 360f), new Color(0.06f,0.08f,0.12f,0.96f));
        AddOutline(_detailGO, new Color(0.4f,0.5f,0.7f,0.7f));

        // Close (×) top-right
        var x = MkButton(_detailGO, "✕", 18,
            new Vector2(1,1), new Vector2(1,1), new Vector2(1,1),
            new Vector2(-8f,-8f), new Vector2(34f,34f), new Color(0.4f,0.2f,0.2f));
        x.GetComponent<Button>().onClick.AddListener(CloseDetail);

        if (existing == null) BuildChooser(slot);
        else                  BuildUpgrade(slot, existing);
    }

    void BuildChooser(int slot)
    {
        MkLabel(MkRow(_detailGO, -14f, 30f), $"BUILD ON PLOT {slot + 1}", 18, FontStyle.Bold,
                TextAnchor.MiddleLeft, new Color(0.85f,0.92f,1f));

        var gm    = GameManager.Instance;
        var kinds = StructureCatalog.AllBuildableKinds;
        float y   = -54f;
        for (int k = 0; k < kinds.Count; k++)
        {
            var kind = kinds[k];
            var d    = StructureCatalog.Get(kind, 1);
            bool biomeOk = StructureCatalog.BuildableOn(kind, _hex.Biome, _hex.IsMountain);
            bool can     = gm != null && gm.CanBuildStructure(_hex, slot, kind);

            var row = MkRow(_detailGO, y, 56f);
            var name = MkLabel(row, $"{d.DisplayName} — {d.ShortTag}", 14, FontStyle.Bold,
                               TextAnchor.UpperLeft, new Color(0.92f,0.90f,0.74f));
            name.rectTransform.offsetMin = new Vector2(8f, 26f);
            name.rectTransform.offsetMax = new Vector2(-110f, -2f);

            string sub = !biomeOk ? StructureCatalog.BiomeRequirement(kind)
                       : !can     ? "Cost: " + CostStr(d) + "  (need resources)"
                                  : "Cost: " + CostStr(d);
            var subL = MkLabel(row, sub, 12, FontStyle.Normal, TextAnchor.LowerLeft,
                               biomeOk ? (can ? new Color(0.78f,0.80f,0.70f) : new Color(0.95f,0.55f,0.45f))
                                       : new Color(0.95f,0.45f,0.40f));
            subL.rectTransform.offsetMin = new Vector2(8f, 2f);
            subL.rectTransform.offsetMax = new Vector2(-110f, -26f);

            var b = MkButton(row, "Build", 14,
                new Vector2(1,0.5f), new Vector2(1,0.5f), new Vector2(1,0.5f),
                new Vector2(-6f,0f), new Vector2(92f,46f),
                can ? new Color(0.20f,0.40f,0.20f) : new Color(0.28f,0.28f,0.30f));
            var btn = b.GetComponent<Button>();
            btn.interactable = can;
            int s_ = slot; var kk = kind;
            btn.onClick.AddListener(() =>
            {
                GameManager.Instance.StartStructure(_hex, s_, kk);
                CloseDetail();
            });

            y -= 60f;
        }
    }

    void BuildUpgrade(int slot, SmallHexStructure s)
    {
        var gm   = GameManager.Instance;
        var cur  = StructureCatalog.Get(s.Kind, s.Level);
        int maxL = StructureCatalog.MaxLevel(s.Kind);

        MkLabel(MkRow(_detailGO, -14f, 30f), $"{cur.DisplayName}  L{s.Level}/{maxL}", 18, FontStyle.Bold,
                TextAnchor.MiddleLeft, new Color(0.85f,0.92f,1f));

        string state = s.State == SlotState.Built ? cur.ShortTag
                                                  : $"Building… {Mathf.CeilToInt(Mathf.Max(0f, s.TimeRemaining))}s";
        MkLabel(MkRow(_detailGO, -50f, 26f), state, 14, FontStyle.Normal,
                TextAnchor.MiddleLeft, new Color(0.78f,0.86f,0.70f));

        if (s.State == SlotState.Built && s.Level < maxL)
        {
            var next   = StructureCatalog.Get(s.Kind, s.Level + 1);
            bool canUp = gm != null && gm.CanUpgradeStructure(_hex, slot);

            MkLabel(MkRow(_detailGO, -88f, 24f), $"Next L{s.Level + 1}: {next.ShortTag}", 13,
                    FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.80f,0.82f,0.66f));
            MkLabel(MkRow(_detailGO, -114f, 24f), "Cost: " + CostStr(next), 13,
                    FontStyle.Normal, TextAnchor.MiddleLeft,
                    canUp ? new Color(0.82f,0.80f,0.62f) : new Color(0.95f,0.55f,0.45f));

            var b = MkButton(_detailGO, "Upgrade", 16,
                new Vector2(0.5f,0), new Vector2(0.5f,0), new Vector2(0.5f,0),
                new Vector2(0f,18f), new Vector2(180f,52f),
                canUp ? new Color(0.20f,0.40f,0.24f) : new Color(0.28f,0.28f,0.30f));
            var btn = b.GetComponent<Button>();
            btn.interactable = canUp;
            int s_ = slot;
            btn.onClick.AddListener(() =>
            {
                GameManager.Instance.StartUpgradeStructure(_hex, s_);
            });
        }
        else if (s.Level >= maxL && s.State == SlotState.Built)
        {
            MkLabel(MkRow(_detailGO, -90f, 24f), "Fully upgraded.", 14, FontStyle.Italic,
                    TextAnchor.MiddleLeft, new Color(0.70f,0.80f,0.70f));
        }
    }

    void CloseDetail()
    {
        if (_detailGO != null) { Destroy(_detailGO); _detailGO = null; }
        _detailSlot = -1;
    }

    static string CostStr(StructureLevelDef d)
    {
        var parts = new List<string>();
        if (d.CostFood  > 0) parts.Add($"{d.CostFood}F");
        if (d.CostWood  > 0) parts.Add($"{d.CostWood}W");
        if (d.CostStone > 0) parts.Add($"{d.CostStone}S");
        if (d.CostGold  > 0) parts.Add($"{d.CostGold}G");
        if (d.CostMana  > 0) parts.Add($"{d.CostMana}M");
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
        go.AddComponent<Image>().color = col;
        return go;
    }

    // A full-width row inside the detail panel at vertical offset y (from top), height h.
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
        var go = new GameObject(label + "Btn");
        go.transform.SetParent(parent.transform, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = aMin; rt.anchorMax = aMax; rt.pivot = pivot;
        rt.anchoredPosition = pos; rt.sizeDelta = size;
        var img = go.AddComponent<Image>(); img.color = bg;
        var btn = go.AddComponent<Button>(); btn.targetGraphic = img;
        var cb = btn.colors;
        cb.normalColor      = bg;
        cb.highlightedColor = Color.Lerp(bg, Color.white, 0.22f);
        cb.pressedColor     = Color.Lerp(bg, Color.black, 0.28f);
        cb.disabledColor    = new Color(0.22f,0.22f,0.22f,0.6f);
        btn.colors = cb;

        var lgo = new GameObject("Lbl");
        lgo.transform.SetParent(go.transform, false);
        var lrt = lgo.AddComponent<RectTransform>();
        lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
        lrt.offsetMin = new Vector2(2,2); lrt.offsetMax = new Vector2(-2,-2);
        var t = lgo.AddComponent<Text>();
        t.text = label; t.font = _font; t.fontSize = fs; t.fontStyle = FontStyle.Bold;
        t.alignment = TextAnchor.MiddleCenter; t.color = Color.white;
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
        t.text = text; t.font = _font; t.fontSize = fs; t.fontStyle = style;
        t.alignment = anchor; t.color = col;
        t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Overflow;
        return t;
    }

    static void AddOutline(GameObject go, Color col)
    {
        var ol = go.AddComponent<Outline>();
        ol.effectColor = col; ol.effectDistance = new Vector2(2,-2);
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
        var m = new Material(sh) { color = c };
        return m;
    }
}
