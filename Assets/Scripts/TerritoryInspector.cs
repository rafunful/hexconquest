using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;

/// <summary>
/// Full-screen territory viewer.  Triggered by clicking any TerritoryGroup in the overworld.
/// Expands each overworld hex into a 7-sub-hex cluster (same geometry as BattleManager)
/// and fills interior gap positions.  Blue = owned, Red = enemy.
/// Has a Back button and, depending on territory state, Attack! or Move Army actions.
/// </summary>
public class TerritoryInspector : MonoBehaviour
{
    public static TerritoryInspector Instance { get; private set; }

    // ── Geometry constants (must match BattleManager so clusters look identical) ─
    private const float HEX_SIZE = 1.1f;
    private static float D => HEX_SIZE * Mathf.Sqrt(3f);
    private static readonly Vector3 ORIGIN = new Vector3(0f, 500f, 0f);

    // ── Runtime ───────────────────────────────────────────────────────────────
    private Camera         _cam;
    private Camera         _mainCam;
    private GameObject     _canvasGO;
    private System.Action  _onClose;
    private bool           _closing;

    private readonly List<Vector3>   _allPos  = new List<Vector3>();
    private readonly HashSet<string> _posKeys = new HashSet<string>();

    // ── Entry point ───────────────────────────────────────────────────────────

    public void Begin(TerritoryGroup group, System.Action onClose)
    {
        Instance = this;
        _onClose = onClose;
        SetupCamera();
        BuildArena(group);
        FitCamera();
        BuildUI(group);
    }

    // ── Camera ────────────────────────────────────────────────────────────────

    void SetupCamera()
    {
        _mainCam = Camera.main ?? Object.FindFirstObjectByType<Camera>();
        if (_mainCam != null) _mainCam.enabled = false;

        var go = new GameObject("TerritoryInspectorCam");
        go.transform.SetParent(transform);
        _cam = go.AddComponent<Camera>();
        _cam.clearFlags       = CameraClearFlags.SolidColor;
        _cam.backgroundColor  = new Color(0.07f, 0.12f, 0.09f);
        _cam.orthographic     = true;
        _cam.orthographicSize = 6f;
        _cam.depth            = 0f;
        _cam.nearClipPlane    = 0.1f;
        _cam.farClipPlane     = 300f;
        go.transform.rotation = Quaternion.Euler(30f, 45f, 0f);
        go.transform.position = ORIGIN + new Vector3(-9.18f, 7.5f, -9.18f);
    }

    void FitCamera()
    {
        if (_cam == null || _allPos.Count == 0) return;
        float aspect = Screen.width / Mathf.Max(Screen.height, 1f);
        if (aspect < 0.1f) aspect = 16f / 9f;

        float maxH = 0f, maxW = 0f;
        Vector3 right = _cam.transform.right;
        Vector3 up    = _cam.transform.up;
        foreach (var p in _allPos)
        {
            Vector3 r = p - ORIGIN;
            maxW = Mathf.Max(maxW, Mathf.Abs(Vector3.Dot(r, right)));
            maxH = Mathf.Max(maxH, Mathf.Abs(Vector3.Dot(r, up)));
        }
        float pad = HEX_SIZE * 3f;
        _cam.orthographicSize = Mathf.Max(maxH + pad, (maxW + pad) / aspect, 4f);
    }

    // ── Arena ─────────────────────────────────────────────────────────────────

    void BuildArena(TerritoryGroup group)
    {
        Color col = group.IsOwned
            ? new Color(0.18f, 0.42f, 0.82f)
            : new Color(0.82f, 0.18f, 0.18f);

        // Ground plane
        var gnd = GameObject.CreatePrimitive(PrimitiveType.Plane);
        gnd.transform.SetParent(transform);
        gnd.transform.position   = ORIGIN + new Vector3(0f, -0.05f, 0f);
        gnd.transform.localScale = new Vector3(14f, 1f, 14f);
        Destroy(gnd.GetComponent<Collider>());
        gnd.GetComponent<Renderer>().material = MakeMat(new Color(0.10f, 0.16f, 0.08f));

        var members = group.Members;
        if (members == null || members.Count == 0) return;

        // Centroid of overworld hex positions (XZ only)
        Vector3 centroid = Vector3.zero;
        foreach (var h in members) { var p = h.transform.position; p.y = 0f; centroid += p; }
        centroid /= members.Count;

        // Derive overworld hex spacing from first neighbour
        float D_world = 2.5f * Mathf.Sqrt(3f);
        if (members[0].Neighbors != null && members[0].Neighbors.Count > 0)
        {
            float d = Vector3.Distance(members[0].transform.position,
                                       members[0].Neighbors[0].transform.position);
            if (d > 0.1f) D_world = d;
        }
        // D_arena = 3*D so adjacent cluster ring hexes share an edge (same as BattleManager)
        float scale = (3f * D) / D_world;

        int ci = 0;
        foreach (var h in members)
        {
            Vector3 p = h.transform.position; p.y = 0f;
            BuildCluster(ci++, ORIGIN + (p - centroid) * scale, col);
        }

        FillGaps(col);
    }

    void BuildCluster(int idx, Vector3 centre, Color col)
    {
        Mesh hexMesh = MakeHexMesh(0.92f);

        for (int local = 0; local <= 6; local++)
        {
            Vector3 pos;
            if (local == 0)
            {
                pos = centre;
            }
            else
            {
                float a = Mathf.Deg2Rad * (60f * (local - 1));
                pos = centre + new Vector3(Mathf.Cos(a) * D, 0f, Mathf.Sin(a) * D);
            }

            string pk = PosKey(pos);
            if (!_posKeys.Add(pk)) continue;   // skip if ring hexes from adjacent clusters overlap
            _allPos.Add(pos);

            var go = new GameObject($"Hex_{idx}_{local}");
            go.transform.SetParent(transform);
            go.transform.position = pos;
            go.AddComponent<MeshFilter>().mesh    = hexMesh;
            go.AddComponent<MeshRenderer>().material = MakeMat(col);

            // Thin grey border line on each hex face
            var lr = new GameObject("Border").AddComponent<LineRenderer>();
            lr.transform.SetParent(go.transform, false);
            lr.useWorldSpace = false; lr.loop = true; lr.positionCount = 6;
            lr.startWidth = lr.endWidth = 0.04f;
            lr.material = MakeMat(new Color(0.8f, 0.8f, 0.8f, 0.35f));
            for (int k = 0; k < 6; k++)
            {
                float ang = Mathf.Deg2Rad * (90f - 60f * k);
                lr.SetPosition(k, new Vector3(
                    Mathf.Cos(ang) * HEX_SIZE * 0.94f, 0.01f,
                    Mathf.Sin(ang) * HEX_SIZE * 0.94f));
            }
        }
    }

    // Single-side gap fill: all adjacent positions belong to the same territory,
    // so just fill every unoccupied neighbour of a cluster hex.
    void FillGaps(Color col)
    {
        float snapTol = D * 0.3f;
        var offsets = new Vector3[6];
        for (int i = 0; i < 6; i++)
        {
            float a = Mathf.Deg2Rad * (60f * i);
            offsets[i] = new Vector3(Mathf.Cos(a) * D, 0f, Mathf.Sin(a) * D);
        }

        Mesh gapMesh = MakeHexMesh(0.92f);
        var  gapKeys = new HashSet<string>();
        var  toAdd   = new List<Vector3>();

        // Snapshot existing positions before adding gaps
        var snapshot = new List<Vector3>(_allPos);

        foreach (var src in snapshot)
        {
            foreach (var off in offsets)
            {
                Vector3 cp = src + off;

                bool occupied = false;
                foreach (var ex in snapshot)
                    if (Vector3.Distance(cp, ex) < snapTol) { occupied = true; break; }
                if (occupied) continue;

                string ck = PosKey(cp);
                if (_posKeys.Contains(ck) || !gapKeys.Add(ck)) continue;

                toAdd.Add(cp);
            }
        }

        foreach (var gp in toAdd)
        {
            _posKeys.Add(PosKey(gp));
            _allPos.Add(gp);

            var go = new GameObject("GapHex");
            go.transform.SetParent(transform);
            go.transform.position = gp;
            go.AddComponent<MeshFilter>().mesh    = gapMesh;
            go.AddComponent<MeshRenderer>().material = MakeMat(col);
        }
    }

    // ── UI ────────────────────────────────────────────────────────────────────

    void BuildUI(TerritoryGroup group)
    {
        _canvasGO = new GameObject("InspectorCanvas");
        var canvas = _canvasGO.AddComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 200;
        var sc = _canvasGO.AddComponent<CanvasScaler>();
        sc.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        sc.referenceResolution = new Vector2(1920f, 1080f);
        sc.matchWidthOrHeight  = 0.5f;
        _canvasGO.AddComponent<GraphicRaycaster>();

        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")
                 ?? Resources.GetBuiltinResource<Font>("Arial.ttf");

        // ── Header bar ────────────────────────────────────────────────────────
        MakePanel(new Vector2(0,1), new Vector2(1,1), new Vector2(0.5f,1f),
                  Vector2.zero, new Vector2(0, 60f), new Color(0,0,0,0.65f));

        bool   owned  = group.IsOwned;
        string title  = owned ? "YOUR TERRITORY" : "ENEMY TERRITORY";
        Color  tCol   = owned ? new Color(0.45f, 0.75f, 1f) : new Color(1f, 0.50f, 0.50f);
        UILabel(font, title,
            new Vector2(0.5f,1f), new Vector2(0.5f,1f),
            new Vector2(0f,-8f), new Vector2(700f,44f),
            26, FontStyle.Bold, tCol);

        // Unit count line (for enemy territories with a garrison)
        bool hasGarrison = !owned && group.Garrison.Exists(u => u.IsAlive);
        if (hasGarrison)
        {
            // R5 — sum garrison MEN per type (regiment headcount), not entry count.
            int sw = 0, ar = 0;
            foreach (var u in group.Garrison)
            {
                if (!u.IsAlive) continue;
                if (u.Type == UnitData.UnitType.Swordsman) sw += u.Men;
                else if (u.Type == UnitData.UnitType.Archer) ar += u.Men;
            }
            UILabel(font, $"Garrison:  {UINum.Fmt(sw)} Swordsmen  |  {UINum.Fmt(ar)} Archers",
                new Vector2(0.5f,1f), new Vector2(0.5f,1f),
                new Vector2(0f,-40f), new Vector2(700f,24f),
                17, FontStyle.Normal, new Color(1f,0.82f,0.82f));
        }

        // ── Bottom bar ────────────────────────────────────────────────────────
        MakePanel(new Vector2(0,0), new Vector2(1,0), new Vector2(0.5f,0f),
                  Vector2.zero, new Vector2(0, 90f), new Color(0,0,0,0.65f));

        // Back button — bottom-left
        var backGO = UIButton(font, "◀  BACK",
            new Vector2(0f,0f), new Vector2(0f,0f), new Vector2(0f,0f),
            new Vector2(24f, 10f), new Vector2(180f, 70f),
            new Color(0.22f, 0.22f, 0.30f), new Color(0.85f, 0.85f, 1f), 22);
        backGO.GetComponent<Button>().onClick.AddListener(Close);

        // Action button — bottom-right (Move Army for owned territories only)
        if (owned)
        {
            var repTile = group.GetRepresentativeTile();
            if (repTile != null)
            {
                var moveGO = UIButton(font, "MOVE ARMY",
                    new Vector2(1f,0f), new Vector2(1f,0f), new Vector2(1f,0f),
                    new Vector2(-24f, 10f), new Vector2(220f, 70f),
                    new Color(0.18f, 0.22f, 0.38f), new Color(0.82f, 0.88f, 1f), 22);
                var captured = repTile;
                moveGO.GetComponent<Button>().onClick.AddListener(() =>
                {
                    if (!GameManager.Instance.ArmyBusy)
                    {
                        Close();
                        GameManager.Instance.MoveArmy(captured);
                    }
                });
            }
        }
    }

    void Close()
    {
        if (_closing) return;
        _closing = true;
        var cb = _onClose;
        Destroy(gameObject);
        cb?.Invoke();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (_mainCam  != null) { _mainCam.enabled = true; _mainCam = null; }
        if (_canvasGO != null) { Destroy(_canvasGO); _canvasGO = null; }
    }

    // ── UI helpers ────────────────────────────────────────────────────────────

    void MakePanel(Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot,
                   Vector2 pos, Vector2 size, Color col)
    {
        var go = new GameObject("Panel");
        go.transform.SetParent(_canvasGO.transform, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
        rt.pivot = pivot; rt.anchoredPosition = pos; rt.sizeDelta = size;
        go.AddComponent<Image>().color = col;
    }

    GameObject UIButton(Font font, string label,
                        Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot,
                        Vector2 pos, Vector2 size, Color bg, Color txt, int fs)
    {
        var go = new GameObject(label);
        go.transform.SetParent(_canvasGO.transform, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
        rt.pivot = pivot; rt.anchoredPosition = pos; rt.sizeDelta = size;
        go.AddComponent<Image>().color = bg;
        go.AddComponent<Button>();

        var lbl = new GameObject("Lbl");
        lbl.transform.SetParent(go.transform, false);
        var lrt = lbl.AddComponent<RectTransform>();
        lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
        lrt.offsetMin = lrt.offsetMax = Vector2.zero;
        var t = lbl.AddComponent<Text>();
        // Parchment fonts; this overlay keeps its dark scrim over the live 3D view.
        t.text = label; t.font = (fs >= 20) ? ParchmentTheme.TitleFont : ParchmentTheme.BodyFont; t.fontSize = fs;
        t.fontStyle = FontStyle.Bold; t.alignment = TextAnchor.MiddleCenter; t.color = txt;
        lbl.AddComponent<Shadow>().effectColor = new Color(0, 0, 0, 0.9f);
        return go;
    }

    void UILabel(Font font, string text,
                 Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size,
                 int fs, FontStyle style, Color col)
    {
        var go = new GameObject(text.Length > 20 ? text[..20] : text);
        go.transform.SetParent(_canvasGO.transform, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = anchor; rt.anchorMax = anchor;
        rt.pivot = pivot; rt.anchoredPosition = pos; rt.sizeDelta = size;
        var t = go.AddComponent<Text>();
        t.text = text; t.font = (fs >= 20 || style == FontStyle.Bold) ? ParchmentTheme.TitleFont : ParchmentTheme.BodyFont; t.fontSize = fs;
        t.fontStyle = style; t.alignment = TextAnchor.UpperCenter; t.color = col;
        go.AddComponent<Shadow>().effectColor = new Color(0, 0, 0, 0.9f);
    }

    // ── Hex geometry ──────────────────────────────────────────────────────────

    static string PosKey(Vector3 p) =>
        $"{Mathf.RoundToInt(p.x * 100)},{Mathf.RoundToInt(p.z * 100)}";

    static Mesh MakeHexMesh(float scale)
    {
        float s = HEX_SIZE * scale;
        var v = new Vector3[7];
        v[0] = Vector3.zero;
        for (int i = 0; i < 6; i++)
        {
            float a = Mathf.Deg2Rad * (90f - 60f * i);
            v[i + 1] = new Vector3(Mathf.Cos(a) * s, 0f, Mathf.Sin(a) * s);
        }
        var m = new Mesh();
        m.vertices  = v;
        m.triangles = new int[] { 0,1,2, 0,2,3, 0,3,4, 0,4,5, 0,5,6, 0,6,1 };
        m.RecalculateNormals();
        return m;
    }

    static Material MakeMat(Color c)
    {
        var m = new Material(Shader.Find("Unlit/Color") ?? Shader.Find("Standard"));
        m.color = c;
        return m;
    }
}
