using UnityEngine;
using UnityEngine.UI;
using System.Collections;
using System.Collections.Generic;

/// <summary>
/// Battle controller.  Arena shape mirrors the actual overworld territory layout:
///   • Every attacker and defender hex expands to a 7-sub-hex cluster (centre + 6-ring).
///   • Ring angles match overworld pointy-top neighbour directions (E, NE, NW, W, SW, SE).
///   • Overworld positions are scaled so adjacent clusters share an edge.
///   • Camera angle matches the overworld isometric view.
/// </summary>
public class BattleManager : MonoBehaviour
{
    public static BattleManager Instance  { get; private set; }
    public static Camera        BattleCam { get; private set; }

    // ── Constants ─────────────────────────────────────────────────────────────
    private static readonly Vector3 ORIGIN = new Vector3(0f, 500f, 0f);

    private const float HEX_SIZE    = 1.1f;
    private const float RESULT_SECS = 3.5f;
    private const float COUNTDOWN_DUR = 3f;

    // Cluster geometry (derived from HEX_SIZE)
    //   D          = sub-hex centre-to-centre distance = HEX_SIZE * sqrt(3)
    //   D_arena    = cluster centre-to-centre distance = 3 * D  (ensures edge-to-edge touching)
    //   ADJ_THRESH = adjacency threshold = 1.1 * D
    //     (adjacent pairs are at exactly D; non-adjacent same-cluster at sqrt(3)*D ≈ 1.73D)
    private static float D          => HEX_SIZE * Mathf.Sqrt(3f);
    private static float ADJ_THRESH => D * 1.1f;

    // ── Runtime ───────────────────────────────────────────────────────────────
    private List<BattleUnit> _attackers = new List<BattleUnit>();
    private List<BattleUnit> _defenders = new List<BattleUnit>();

    public bool BattleStarted { get; private set; }
    private bool  _battleOver;
    private bool  _inFormation = true;
    private float _countdownTimer = COUNTDOWN_DUR;
    private float _resultTimer;

    // Hex data
    private Dictionary<int, Vector3>         _hexPos       = new Dictionary<int, Vector3>();
    private Dictionary<int, BattleUnit>       _hexOccupied  = new Dictionary<int, BattleUnit>();
    private Dictionary<BattleUnit, int>       _unitHex      = new Dictionary<BattleUnit, int>();
    private Dictionary<int, GameObject>       _hexGOs       = new Dictionary<int, GameObject>();
    private Dictionary<int, List<int>>        _hexNeighbors = new Dictionary<int, List<int>>();
    private Dictionary<(int, int), int>       _hexDist      = new Dictionary<(int, int), int>();
    private List<int>                         _playerKeys   = new List<int>();
    private HashSet<int>                      _playerKeySet = new HashSet<int>();
    private List<int>                         _defenderKeys = new List<int>();

    // Drag state
    private BattleUnit _dragUnit;
    private int        _dragFromKey = -1;
    private Plane      _dragPlane;

    // UI
    private Text          _statusText;
    private Text          _atkInfo;
    private Text          _defInfo;
    private Text          _headerTitle;
    private GameObject    _formationHUD;
    private GameObject    _beginBtnGO;
    private RectTransform _beginBtnRT;
    private GameObject    _retreatBtnGO;
    private RectTransform _retreatBtnRT;
    private GameObject    _begin3DBtnGO;
    private GameObject    _battleCanvasGO;
    private Camera        _mainCam;

    private Vector3             _camRestPos;
    private System.Action<bool> _onComplete;
    private System.Action       _onRetreat;

    // Cached attack direction for button positioning
    private Vector3 _fwdAxis;

    // ── Entry point ───────────────────────────────────────────────────────────

    public void Begin(System.Action<bool> onComplete, System.Action onRetreat = null)
    {
        Instance    = this;
        _onComplete = onComplete;
        _onRetreat  = onRetreat;

        SetupCamera();
        BuildHexArena();
        FitCameraToArena();
        BuildUI();
        SpawnUnits();
    }

    // ── Camera ────────────────────────────────────────────────────────────────

    void SetupCamera()
    {
        // Disable main camera so BattleCam is the sole active camera.
        // In URP, two simultaneous Base cameras cause BattleCam's SolidColor clear
        // to wipe the ScreenSpaceOverlay canvas pass, making all UI invisible.
        _mainCam = Camera.main;
        if (_mainCam == null) _mainCam = Object.FindFirstObjectByType<Camera>();
        if (_mainCam != null) _mainCam.enabled = false;

        var go = new GameObject("BattleCam");
        go.transform.SetParent(transform);
        BattleCam = go.AddComponent<Camera>();

        BattleCam.clearFlags       = CameraClearFlags.SolidColor;
        BattleCam.backgroundColor  = new Color(0.08f, 0.14f, 0.10f);
        BattleCam.orthographic     = true;
        BattleCam.orthographicSize = 6f;   // will be adjusted by FitCameraToArena
        BattleCam.depth            = 0f;   // sole camera, depth 0 is fine
        BattleCam.nearClipPlane    = 0.1f;
        BattleCam.farClipPlane     = 300f;

        // Fixed isometric angle — matches overworld camera Euler(30, 45, 0).
        go.transform.rotation = Quaternion.Euler(30f, 45f, 0f);
        go.transform.position = ORIGIN + new Vector3(-9.18f, 7.5f, -9.18f);
        _camRestPos = go.transform.position;

        // Cache attack direction for arena layout use
        _fwdAxis = BattleContext.AttackDirection;
        if (_fwdAxis.sqrMagnitude < 0.01f) _fwdAxis = new Vector3(1f, 0f, 1f).normalized;
    }

    // After building hexes, resize orthoSize to fit the arena with padding.
    void FitCameraToArena()
    {
        if (BattleCam == null || _hexPos.Count == 0) return;

        float aspect = Screen.width / Mathf.Max(Screen.height, 1f);
        if (aspect < 0.1f) aspect = 16f / 9f;

        float maxH = 0f, maxW = 0f;
        Vector3 camRight = BattleCam.transform.right;
        Vector3 camUp    = BattleCam.transform.up;
        foreach (var pos in _hexPos.Values)
        {
            Vector3 rel = pos - ORIGIN;
            maxW = Mathf.Max(maxW, Mathf.Abs(Vector3.Dot(rel, camRight)));
            maxH = Mathf.Max(maxH, Mathf.Abs(Vector3.Dot(rel, camUp)));
        }
        float pad = HEX_SIZE * 3f;
        BattleCam.orthographicSize = Mathf.Max(maxH + pad, (maxW + pad) / aspect, 4f);
    }

    // ── Hex arena ─────────────────────────────────────────────────────────────

    void BuildHexArena()
    {
        // Ground (larger to accommodate full territories)
        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.transform.SetParent(transform);
        ground.transform.position   = ORIGIN + new Vector3(0f, -0.05f, 0f);
        ground.transform.localScale = new Vector3(16f, 1f, 16f);
        Destroy(ground.GetComponent<Collider>());
        ground.GetComponent<Renderer>().material = MakeMat(new Color(0.12f, 0.19f, 0.10f));

        var atkAll = BattleContext.AttackerAllHexes;
        var defAll = BattleContext.DefenderAllHexes;

        if (atkAll == null || defAll == null || atkAll.Count == 0 || defAll.Count == 0)
        {
            BuildFallbackGrid();
            return;
        }

        // Centroid of all territory hexes combined (XZ only)
        Vector3 centroid = Vector3.zero;
        int total = atkAll.Count + defAll.Count;
        foreach (var h in atkAll) { var p = h.transform.position; p.y = 0f; centroid += p; }
        foreach (var h in defAll) { var p = h.transform.position; p.y = 0f; centroid += p; }
        centroid /= total;

        // Derive overworld hex neighbour distance
        float D_world = 2.5f * Mathf.Sqrt(3f);
        var firstHex = atkAll[0];
        if (firstHex.Neighbors != null && firstHex.Neighbors.Count > 0)
        {
            float d = Vector3.Distance(firstHex.transform.position,
                                       firstHex.Neighbors[0].transform.position);
            if (d > 0.1f) D_world = d;
        }

        // Each overworld hex expands to a 1+6 ring cluster.
        // Adjacent cluster centres must be exactly D_arena = 3*D apart so that
        // the touching ring sub-hexes (E ring of left ↔ W ring of right) share an edge.
        // D_arena / D_world gives the scale from overworld positions to arena positions.
        float D_arena = 3f * D;          // D = HEX_SIZE * sqrt(3)
        float scale   = D_arena / D_world;

        // Push territories apart by D along the attack axis so gap fills don't overlap
        Vector3 atkSep = -_fwdAxis * D;
        Vector3 defSep =  _fwdAxis * D;

        int clusterIdx = 0;
        foreach (var h in atkAll)
        {
            Vector3 p = h.transform.position; p.y = 0f;
            Vector3 arenaPos = ORIGIN + (p - centroid) * scale + atkSep;
            BuildCluster(clusterIdx++, arenaPos, isPlayer: true);
        }
        foreach (var h in defAll)
        {
            Vector3 p = h.transform.position; p.y = 0f;
            Vector3 arenaPos = ORIGIN + (p - centroid) * scale + defSep;
            BuildCluster(clusterIdx++, arenaPos, isPlayer: false);
        }

        FillGapHexes();
        BuildAdjacency();
        PrecomputeDistances();
    }

    /// <summary>
    /// Places 7 pointy-top hexes: index 0 = cluster centre, indices 1–6 = ring.
    /// Ring angles match overworld pointy-top neighbour directions: E, NE, NW, W, SW, SE.
    /// key = clusterIdx * 100 + localHex (0–6).
    /// </summary>
    void BuildCluster(int clusterIdx, Vector3 centre, bool isPlayer)
    {
        int   baseKey  = clusterIdx * 100;
        float ringR    = D;            // centre-to-ring distance = HEX_SIZE * sqrt(3)
        float labelY   = 45f;         // matches overworld camera yaw

        Mesh hexMesh = MakeHexMesh(0.92f);
        Mesh colMesh = MakeHexMesh(0.85f);
        Color baseCol = isPlayer ? new Color(0.18f, 0.42f, 0.82f)
                                 : new Color(0.82f, 0.18f, 0.18f);

        for (int local = 0; local <= 6; local++)
        {
            int     key = baseKey + local;
            Vector3 pos;

            if (local == 0)
                pos = centre;
            else
            {
                // Ring at 0°,60°,120°,180°,240°,300° from +X (East,NE,NW,W,SW,SE)
                // matches the 6 neighbour directions of a pointy-top hex grid.
                float a = Mathf.Deg2Rad * (60f * (local - 1));
                pos = centre + new Vector3(Mathf.Cos(a) * ringR, 0f, Mathf.Sin(a) * ringR);
            }

            _hexPos[key] = pos;
            if (isPlayer) { _playerKeys.Add(key); _playerKeySet.Add(key); }
            else          _defenderKeys.Add(key);

            var hexGO = new GameObject($"Hex_C{clusterIdx}_{local}");
            hexGO.transform.SetParent(transform);
            hexGO.transform.position = pos;

            var mf = hexGO.AddComponent<MeshFilter>(); mf.mesh = hexMesh;
            var mr = hexGO.AddComponent<MeshRenderer>(); mr.material = MakeMat(baseCol);
            _hexGOs[key] = hexGO;

            if (isPlayer)
            {
                var mc = hexGO.AddComponent<MeshCollider>();
                mc.sharedMesh = colMesh;
            }

            // Border LineRenderer
            var lr = new GameObject("Border").AddComponent<LineRenderer>();
            lr.transform.SetParent(hexGO.transform, false);
            lr.useWorldSpace = false; lr.loop = true; lr.positionCount = 6;
            lr.startWidth = lr.endWidth = 0.04f;
            lr.material = MakeMat(new Color(0.8f, 0.8f, 0.8f, 0.35f));
            for (int k = 0; k < 6; k++)
            {
                float a = Mathf.Deg2Rad * (90f - 60f * k);
                lr.SetPosition(k, new Vector3(Mathf.Cos(a) * HEX_SIZE * 0.94f, 0.01f, Mathf.Sin(a) * HEX_SIZE * 0.94f));
            }

            // Zone label (P / E) lying flat on hex face
            var lbl = new GameObject("Label").AddComponent<TextMesh>();
            lbl.transform.SetParent(hexGO.transform, false);
            lbl.transform.localPosition = new Vector3(0f, 0.1f, 0f);
            lbl.transform.rotation = Quaternion.Euler(90f, labelY, 0f);
            lbl.text          = isPlayer ? "P" : "E";
            lbl.fontSize      = 24;
            lbl.characterSize = 0.12f;
            lbl.anchor        = TextAnchor.MiddleCenter;
            lbl.color         = isPlayer ? new Color(0.5f, 0.8f, 1f, 0.5f)
                                         : new Color(1f, 0.5f, 0.5f, 0.5f);
        }
    }

    // Each territory is filled independently, identical to how the inspector does it.
    // No border logic — every hex each territory has in inspect view is preserved.
    // The only skip: don't place a gap on top of the other side's cluster hex (already there).
    void FillGapHexes()
    {
        if (_hexPos.Count == 0) return;

        var offsets = new Vector3[6];
        for (int i = 0; i < 6; i++)
        {
            float a = Mathf.Deg2Rad * (60f * i);
            offsets[i] = new Vector3(Mathf.Cos(a) * D, 0f, Mathf.Sin(a) * D);
        }

        var atkPosList = new List<Vector3>();
        var defPosList = new List<Vector3>();
        foreach (var kv in _hexPos)
        {
            if (_playerKeySet.Contains(kv.Key)) atkPosList.Add(kv.Value);
            else                                defPosList.Add(kv.Value);
        }

        var atkCluster = new HashSet<string>();
        var defCluster = new HashSet<string>();
        foreach (var p in atkPosList) atkCluster.Add(HexKey(p));
        foreach (var p in defPosList) defCluster.Add(HexKey(p));

        Mesh gapMesh = MakeHexMesh(0.92f);
        Mesh colMesh = MakeHexMesh(0.85f);
        int  nextKey  = 100000;

        // Attacker fill — exactly as inspector, skip only defender cluster hexes
        var atkSeen = new HashSet<string>(atkCluster);
        foreach (var src in atkPosList)
            for (int i = 0; i < 6; i++)
            {
                Vector3 cp = src + offsets[i];
                string  ck = HexKey(cp);
                if (!atkSeen.Add(ck))        continue;
                if (defCluster.Contains(ck)) continue;
                SpawnGapHex(cp, nextKey++, true, gapMesh, colMesh);
            }

        // Defender fill — exactly as inspector, skip only attacker cluster hexes
        var defSeen = new HashSet<string>(defCluster);
        foreach (var src in defPosList)
            for (int i = 0; i < 6; i++)
            {
                Vector3 cp = src + offsets[i];
                string  ck = HexKey(cp);
                if (!defSeen.Add(ck))        continue;
                if (atkCluster.Contains(ck)) continue;
                SpawnGapHex(cp, nextKey++, false, gapMesh, colMesh);
            }
    }

    static string HexKey(Vector3 p) =>
        $"{Mathf.RoundToInt(p.x * 100)},{Mathf.RoundToInt(p.z * 100)}";

    void SpawnGapHex(Vector3 pos, int key, bool isPlayer, Mesh gapMesh, Mesh colMesh)
    {
        _hexPos[key] = pos;
        if (isPlayer) { _playerKeySet.Add(key); _playerKeys.Add(key); }
        else            _defenderKeys.Add(key);

        Color col = isPlayer ? new Color(0.18f, 0.42f, 0.82f)
                             : new Color(0.82f, 0.18f, 0.18f);

        var go = new GameObject("GapHex");
        go.transform.SetParent(transform);
        go.transform.position = pos;
        _hexGOs[key] = go;

        go.AddComponent<MeshFilter>().mesh = gapMesh;
        go.AddComponent<MeshRenderer>().material = MakeMat(col);

        if (isPlayer)
        {
            var mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = colMesh;
        }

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

    void BuildAdjacency()
    {
        float thresh = ADJ_THRESH;
        var keys = new List<int>(_hexPos.Keys);

        foreach (int k in keys)
        {
            _hexNeighbors[k] = new List<int>();
            foreach (int other in keys)
            {
                if (other == k) continue;
                if (Vector3.Distance(_hexPos[k], _hexPos[other]) <= thresh)
                    _hexNeighbors[k].Add(other);
            }
        }
    }

    void PrecomputeDistances()
    {
        var keys = new List<int>(_hexPos.Keys);
        foreach (int start in keys)
        {
            var visited = new Dictionary<int, int> { [start] = 0 };
            var queue   = new Queue<int>();
            queue.Enqueue(start);

            while (queue.Count > 0)
            {
                int cur  = queue.Dequeue();
                int dist = visited[cur];
                if (!_hexNeighbors.TryGetValue(cur, out var nbs)) continue;
                foreach (int nb in nbs)
                {
                    if (visited.ContainsKey(nb)) continue;
                    visited[nb] = dist + 1;
                    queue.Enqueue(nb);
                }
            }

            foreach (var kv in visited)
                _hexDist[(start, kv.Key)] = kv.Value;
        }
    }

    // ── Fallback 4×6 flat-top grid (used when no overworld context) ───────────

    private const int   FB_COLS        = 4;
    private const int   FB_ROWS        = 6;
    private const int   FB_PLAYER_ROWS = 2;
    private const int   FB_ENEMY_ROWS  = 2;

    void BuildFallbackGrid()
    {
        Mesh hexMesh = MakeHexMesh(0.97f);
        Mesh colMesh = MakeHexMesh(0.85f);

        for (int row = 0; row < FB_ROWS; row++)
        for (int col = 0; col < FB_COLS; col++)
        {
            int     key      = col * 100 + row;
            Vector3 pos      = FallbackHexPos(col, row);
            _hexPos[key]     = pos;

            bool isPlayer = row < FB_PLAYER_ROWS;
            bool isEnemy  = row >= FB_ROWS - FB_ENEMY_ROWS;
            if (isPlayer) { _playerKeys.Add(key); _playerKeySet.Add(key); }
            else if (isEnemy) _defenderKeys.Add(key);

            var hexGO = new GameObject($"Hex_{col}_{row}");
            hexGO.transform.SetParent(transform);
            hexGO.transform.position = pos;

            var mf = hexGO.AddComponent<MeshFilter>(); mf.mesh = hexMesh;
            var mr = hexGO.AddComponent<MeshRenderer>();
            Color baseCol = isPlayer ? new Color(0.18f, 0.42f, 0.82f)
                          : isEnemy  ? new Color(0.82f, 0.18f, 0.18f)
                                     : new Color(0.48f, 0.40f, 0.28f);
            mr.material = MakeMat(baseCol);
            _hexGOs[key] = hexGO;

            if (isPlayer)
            {
                var mc = hexGO.AddComponent<MeshCollider>();
                mc.sharedMesh = colMesh;
            }

            var lr = new GameObject("Border").AddComponent<LineRenderer>();
            lr.transform.SetParent(hexGO.transform, false);
            lr.useWorldSpace = false; lr.loop = true; lr.positionCount = 6;
            lr.startWidth = lr.endWidth = 0.04f;
            lr.material = MakeMat(new Color(0.8f, 0.8f, 0.8f, 0.35f));
            for (int k = 0; k < 6; k++)
            {
                float a = Mathf.Deg2Rad * (90f - 60f * k);
                lr.SetPosition(k, new Vector3(Mathf.Cos(a) * HEX_SIZE * 0.94f, 0.01f, Mathf.Sin(a) * HEX_SIZE * 0.94f));
            }

            if (isPlayer || isEnemy)
            {
                var tm = new GameObject("Label").AddComponent<TextMesh>();
                tm.transform.SetParent(hexGO.transform, false);
                tm.transform.localPosition = new Vector3(0f, 0.1f, 0f);
                tm.transform.rotation = Quaternion.Euler(90f, 45f, 0f);
                tm.text = isPlayer ? "P" : "E";
                tm.fontSize = 24; tm.characterSize = 0.12f;
                tm.anchor = TextAnchor.MiddleCenter;
                tm.color  = isPlayer ? new Color(0.5f, 0.8f, 1f, 0.5f)
                                     : new Color(1f, 0.5f, 0.5f, 0.5f);
            }
        }

        // Build adjacency for fallback grid too
        BuildAdjacency();
        PrecomputeDistances();
    }

    Vector3 FallbackHexPos(int col, int row)
    {
        float xS = HEX_SIZE * Mathf.Sqrt(3f), zS = HEX_SIZE * 1.5f;
        float x  = col * xS + (row % 2 == 1 ? xS * 0.5f : 0f), z = row * zS;
        float cx = (FB_COLS - 1) * xS * 0.5f, cz = (FB_ROWS - 1) * zS * 0.5f;
        return ORIGIN + new Vector3(x - cx, 0f, z - cz);
    }

    Mesh MakeHexMesh(float scale = 0.97f)
    {
        var mesh  = new Mesh();
        var verts = new Vector3[7];
        verts[0]  = Vector3.zero;
        for (int i = 0; i < 6; i++)
        {
            float a = Mathf.Deg2Rad * (90f - 60f * i);
            verts[i + 1] = new Vector3(Mathf.Cos(a) * HEX_SIZE * scale, 0f, Mathf.Sin(a) * HEX_SIZE * scale);
        }
        mesh.vertices  = verts;
        mesh.triangles = new int[] { 0,1,2, 0,2,3, 0,3,4, 0,4,5, 0,5,6, 0,6,1 };
        mesh.RecalculateNormals();
        return mesh;
    }

    // ── Unit spawning ─────────────────────────────────────────────────────────

    void SpawnUnits()
    {
        // R5 — spawn the EPHEMERAL ≤10 sprite allocation (already living, full-HP); casualties are
        // folded back into the source regiments per-type after the battle (GameManager.ReconcileSurvivors).
        PlaceEnemyFormation(BattleContext.DefenderSprites ?? new List<UnitData>());
        PlacePlayerFormation(BattleContext.AttackerSprites ?? new List<UnitData>());

        foreach (var u in _attackers) u.SetEnemies(_defenders);
        foreach (var u in _defenders) u.SetEnemies(_attackers);

        RefreshInfo();
    }

    void PlacePlayerFormation(List<UnitData> units)
    {
        // Front keys = player keys with largest fwdAxis projection (closest to enemy)
        var keys = new List<int>(_playerKeys);
        keys.Sort((a, b) => Vector3.Dot(_hexPos[b] - ORIGIN, _fwdAxis)
                          .CompareTo(Vector3.Dot(_hexPos[a] - ORIGIN, _fwdAxis)));

        // R4 — melee (Sword/Spear/Knight) take the front keys; ranged (Archer/Siege/Mage) the back.
        var melee  = FilterByRanged(units, false);
        var ranged = FilterByRanged(units, true);

        int k = 0;
        foreach (var ud in melee)  { if (k < keys.Count) SpawnUnit(ud, keys[k++], true); }
        foreach (var ud in ranged) { if (k < keys.Count) SpawnUnit(ud, keys[k++], true); }
    }

    void PlaceEnemyFormation(List<UnitData> units)
    {
        // Front keys = defender keys with smallest fwdAxis projection (closest to attacker)
        var keys = new List<int>(_defenderKeys);
        keys.Sort((a, b) => Vector3.Dot(_hexPos[a] - ORIGIN, _fwdAxis)
                          .CompareTo(Vector3.Dot(_hexPos[b] - ORIGIN, _fwdAxis)));

        // R4 — melee front, ranged back (mirrors PlacePlayerFormation).
        var melee  = FilterByRanged(units, false);
        var ranged = FilterByRanged(units, true);

        int k = 0;
        foreach (var ud in melee)  { if (k < keys.Count) SpawnUnit(ud, keys[k++], false); }
        foreach (var ud in ranged) { if (k < keys.Count) SpawnUnit(ud, keys[k++], false); }
    }

    void SpawnUnit(UnitData ud, int hexKey, bool isAttacker)
    {
        if (_hexOccupied.ContainsKey(hexKey))
        {
            bool isPlayer = _playerKeySet.Contains(hexKey);
            var  zoneKeys = isPlayer ? _playerKeys : _defenderKeys;
            foreach (int k in zoneKeys)
                if (!_hexOccupied.ContainsKey(k)) { hexKey = k; break; }
        }

        if (!_hexPos.TryGetValue(hexKey, out Vector3 pos)) return;

        var go = new GameObject($"Unit_{(isAttacker ? "A" : "D")}");
        go.transform.SetParent(transform);
        go.transform.position = pos + new Vector3(0f, 0.1f, 0f);

        var bu = go.AddComponent<BattleUnit>();
        bu.Init(ud, isAttacker);
        bu.CurrentHexKey = hexKey;

        if (isAttacker)
        {
            _attackers.Add(bu);
            var sc = go.AddComponent<SphereCollider>();
            sc.radius = 0.85f;
            sc.center = Vector3.up * 0.6f;
        }
        else
        {
            _defenders.Add(bu);
        }

        _hexOccupied[hexKey] = bu;
        _unitHex[bu]         = hexKey;
    }

    // ── UI ────────────────────────────────────────────────────────────────────

    void BuildUI()
    {
        var canvasGO = new GameObject("BattleCanvas");
        _battleCanvasGO = canvasGO;   // stored for explicit cleanup in OnDestroy
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 200;

        var sc = canvasGO.AddComponent<CanvasScaler>();
        sc.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        sc.referenceResolution = new Vector2(1920f, 1080f);
        sc.matchWidthOrHeight  = 0.5f;
        canvasGO.AddComponent<GraphicRaycaster>();

        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")
                 ?? Resources.GetBuiltinResource<Font>("Arial.ttf");

        // Header bar
        var header = new GameObject("Header");
        header.transform.SetParent(canvasGO.transform, false);
        var hrt = header.AddComponent<RectTransform>();
        hrt.anchorMin = new Vector2(0, 1); hrt.anchorMax = new Vector2(1, 1);
        hrt.pivot = new Vector2(0.5f, 1f);
        hrt.anchoredPosition = Vector2.zero;
        hrt.sizeDelta = new Vector2(0, 80f);
        header.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.60f);

        UILabel(canvasGO, font, "YOUR ARMY",
            new Vector2(0f,1f), new Vector2(0f,1f), new Vector2(18f,-8f), new Vector2(300f,32f),
            24, FontStyle.Bold, new Color(0.45f,0.75f,1f));

        _atkInfo = UILabel(canvasGO, font, "",
            new Vector2(0f,1f), new Vector2(0f,1f), new Vector2(18f,-42f), new Vector2(300f,36f),
            18, FontStyle.Normal, new Color(0.88f,0.92f,1f));
        _atkInfo.alignment = TextAnchor.UpperLeft;

        UILabel(canvasGO, font, "ENEMY",
            new Vector2(1f,1f), new Vector2(1f,1f), new Vector2(-18f,-8f), new Vector2(300f,32f),
            24, FontStyle.Bold, new Color(1f,0.4f,0.4f));

        _defInfo = UILabel(canvasGO, font, "",
            new Vector2(1f,1f), new Vector2(1f,1f), new Vector2(-18f,-42f), new Vector2(300f,36f),
            18, FontStyle.Normal, new Color(1f,0.88f,0.88f));
        _defInfo.alignment = TextAnchor.UpperRight;

        _headerTitle = UILabel(canvasGO, font, "⚔  FORMATION  ⚔",
            new Vector2(0.5f,1f), new Vector2(0.5f,1f), new Vector2(0f,-12f), new Vector2(600f,54f),
            28, FontStyle.Bold, new Color(1f,0.85f,0.2f));

        _formationHUD = new GameObject("FormationHUD");
        var frt = _formationHUD.AddComponent<RectTransform>();
        _formationHUD.transform.SetParent(canvasGO.transform, false);
        frt.anchorMin = Vector2.zero; frt.anchorMax = Vector2.one;
        frt.offsetMin = frt.offsetMax = Vector2.zero;

        UILabel(_formationHUD, font, "Drag units to reposition, then press BEGIN BATTLE.",
            new Vector2(0.5f,0.5f), new Vector2(0.5f,0.5f), new Vector2(0f,-255f), new Vector2(820f,36f),
            20, FontStyle.Normal, new Color(0.95f,0.95f,0.95f));

        // ── Bottom-left buttons ─────────────────────────────────────────────────
        _beginBtnGO = new GameObject("BeginBtn");
        _beginBtnGO.transform.SetParent(canvasGO.transform, false);
        _beginBtnRT = _beginBtnGO.AddComponent<RectTransform>();
        _beginBtnRT.anchorMin = _beginBtnRT.anchorMax = Vector2.zero; // bottom-left
        _beginBtnRT.pivot     = Vector2.zero;
        _beginBtnRT.anchoredPosition = new Vector2(24f, 24f);
        _beginBtnRT.sizeDelta = new Vector2(420f, 90f);
        _beginBtnGO.AddComponent<Image>().color = new Color(1f, 0.75f, 0.05f);
        UILabel(_beginBtnGO, font, "BEGIN BATTLE",
            new Vector2(0.5f,0.5f), new Vector2(0.5f,0.5f), Vector2.zero, new Vector2(420f,90f),
            30, FontStyle.Bold, new Color(0.08f, 0.04f, 0f));

        _retreatBtnGO = new GameObject("RetreatBtn");
        _retreatBtnGO.transform.SetParent(canvasGO.transform, false);
        _retreatBtnRT = _retreatBtnGO.AddComponent<RectTransform>();
        _retreatBtnRT.anchorMin = _retreatBtnRT.anchorMax = Vector2.zero; // bottom-left
        _retreatBtnRT.pivot     = Vector2.zero;
        _retreatBtnRT.anchoredPosition = new Vector2(24f, 126f);   // 24 + 90 + 12 gap
        _retreatBtnRT.sizeDelta = new Vector2(220f, 70f);
        _retreatBtnGO.AddComponent<Image>().color = new Color(0.55f, 0.08f, 0.08f);
        UILabel(_retreatBtnGO, font, "◀  RETREAT",
            new Vector2(0.5f,0.5f), new Vector2(0.5f,0.5f), Vector2.zero, new Vector2(220f,70f),
            24, FontStyle.Bold, new Color(1f, 0.82f, 0.82f));

        _statusText = UILabel(canvasGO, font, "",
            new Vector2(0.5f,0.5f), new Vector2(0.5f,0.5f), Vector2.zero, new Vector2(900f,160f),
            90, FontStyle.Bold, Color.white);
        _statusText.alignment = TextAnchor.MiddleCenter;
        _statusText.gameObject.SetActive(false);

        Build3DBeginButton();
    }

    void Build3DBeginButton()
    {
        _begin3DBtnGO = new GameObject("BeginBtn3D");
        _begin3DBtnGO.transform.SetParent(transform);

        // Compute attacker centroid in arena space
        Vector3 atkCenter = Vector3.zero;
        foreach (var k in _playerKeys) atkCenter += _hexPos[k];
        if (_playerKeys.Count > 0) atkCenter /= _playerKeys.Count;

        // Find how far back the attacker formation extends away from the enemy
        float maxBack = D * 2f;
        foreach (var k in _playerKeys)
        {
            float d = Vector3.Dot(atkCenter - _hexPos[k], _fwdAxis);
            if (d > maxBack) maxBack = d;
        }

        Vector3 btnPos = atkCenter - _fwdAxis * (maxBack + D * 2f);
        btnPos.y = ORIGIN.y + 0.4f;
        _begin3DBtnGO.transform.position = btnPos;

        var mf = _begin3DBtnGO.AddComponent<MeshFilter>();
        mf.mesh = MakeQuadMesh(3.6f, 0.78f);

        var mr = _begin3DBtnGO.AddComponent<MeshRenderer>();
        mr.material = MakeMat(new Color(1f, 0.75f, 0.05f));

        var bc = _begin3DBtnGO.AddComponent<BoxCollider>();
        bc.size   = new Vector3(3.6f, 0.78f, 0.1f);
        bc.center = Vector3.zero;

        var labelGO = new GameObject("Label");
        labelGO.transform.SetParent(_begin3DBtnGO.transform, false);
        labelGO.transform.localPosition = new Vector3(0f, 0f, 0.06f);
        var tm = labelGO.AddComponent<TextMesh>();
        tm.text = "BEGIN BATTLE"; tm.fontSize = 32; tm.characterSize = 0.10f;
        tm.fontStyle = FontStyle.Bold; tm.anchor = TextAnchor.MiddleCenter;
        tm.color = new Color(0.08f, 0.04f, 0f);

        if (BattleCam != null)
        {
            Vector3 towardsCam = (BattleCam.transform.position - btnPos).normalized;
            _begin3DBtnGO.transform.rotation = Quaternion.LookRotation(towardsCam, BattleCam.transform.up);
        }
    }

    static Mesh MakeQuadMesh(float w, float h)
    {
        var mesh = new Mesh();
        float hw = w * 0.5f, hh = h * 0.5f;
        mesh.vertices  = new Vector3[] {
            new Vector3(-hw,-hh,0f), new Vector3(hw,-hh,0f),
            new Vector3( hw, hh,0f), new Vector3(-hw, hh,0f)
        };
        mesh.triangles = new int[] { 0,1,2, 0,2,3 };
        mesh.RecalculateNormals();
        return mesh;
    }

    void Retreat()
    {
        StopAllCoroutines();
        Instance  = null;
        BattleCam = null;
        var cb = _onRetreat;
        Destroy(gameObject);
        cb?.Invoke();
    }

    void OnBeginBattle()
    {
        _inFormation = false;
        _formationHUD.SetActive(false);
        if (_beginBtnGO)   _beginBtnGO.SetActive(false);
        if (_retreatBtnGO) _retreatBtnGO.SetActive(false);
        if (_begin3DBtnGO) _begin3DBtnGO.SetActive(false);
        _headerTitle.text = "⚔  AUTO BATTLE  ⚔";
        _countdownTimer = COUNTDOWN_DUR;

        foreach (var u in _attackers) u.SetEnemies(_defenders);
        foreach (var u in _defenders) u.SetEnemies(_attackers);

        _statusText.gameObject.SetActive(true);
    }

    // ── Update ────────────────────────────────────────────────────────────────

    void Update()
    {
        if (_inFormation)
        {
            HandleFormationDrag();
            return;
        }

        if (!BattleStarted)
        {
            _countdownTimer -= Time.deltaTime;
            if (_countdownTimer > 0f)
            {
                _statusText.text     = Mathf.CeilToInt(_countdownTimer).ToString();
                _statusText.color    = new Color(1f, 0.88f, 0.20f);
                _statusText.fontSize = 90;
            }
            else if (_countdownTimer > -0.8f)
            {
                _statusText.text     = "BATTLE!";
                _statusText.color    = new Color(1f, 0.30f, 0.10f);
                _statusText.fontSize = 80;
            }
            else
            {
                BattleStarted = true;
                _statusText.gameObject.SetActive(false);
            }
            return;
        }

        if (_battleOver)
        {
            _resultTimer += Time.deltaTime;
            if (Time.frameCount % 15 == 0) RefreshInfo();
            if (_resultTimer >= RESULT_SECS) Conclude();
            return;
        }

        bool atkAlive = HasAlive(_attackers);
        bool defAlive = HasAlive(_defenders);
        if (!atkAlive || !defAlive)
        {
            _battleOver               = true;
            BattleContext.AttackerWon = atkAlive;
            ShowResult(BattleContext.AttackerWon);
        }

        if (Time.frameCount % 8 == 0) RefreshInfo();
    }

    // ── Formation drag ────────────────────────────────────────────────────────

    void HandleFormationDrag()
    {
        if (BattleCam == null) return;

        if (Input.GetMouseButtonDown(0))
        {
            if (_retreatBtnRT != null && _retreatBtnGO != null && _retreatBtnGO.activeSelf &&
                RectTransformUtility.RectangleContainsScreenPoint(_retreatBtnRT, Input.mousePosition, null))
            {
                Retreat(); return;
            }

            if (_beginBtnRT != null && _beginBtnGO != null && _beginBtnGO.activeSelf &&
                RectTransformUtility.RectangleContainsScreenPoint(_beginBtnRT, Input.mousePosition, null))
            {
                OnBeginBattle(); return;
            }

            Ray ray = BattleCam.ScreenPointToRay(Input.mousePosition);
            if (Physics.Raycast(ray, out RaycastHit hit, 300f))
            {
                if (_begin3DBtnGO != null && _begin3DBtnGO.activeSelf &&
                    hit.collider.gameObject == _begin3DBtnGO)
                {
                    OnBeginBattle(); return;
                }

                var bu = hit.collider.GetComponent<BattleUnit>()
                      ?? hit.collider.GetComponentInParent<BattleUnit>();
                if (bu != null && bu.IsAttacker && _unitHex.ContainsKey(bu))
                {
                    _dragUnit    = bu;
                    _dragFromKey = _unitHex[bu];
                    _dragPlane   = new Plane(Vector3.up, bu.transform.position);
                    _hexOccupied.Remove(_dragFromKey);
                    SetHexHighlight(_dragFromKey, true);
                }
            }
        }

        if (_dragUnit != null && Input.GetMouseButton(0))
        {
            Ray ray = BattleCam.ScreenPointToRay(Input.mousePosition);
            if (_dragPlane.Raycast(ray, out float dist))
                _dragUnit.transform.position = ray.GetPoint(dist) + Vector3.up * 0.1f;
        }

        if (_dragUnit != null && Input.GetMouseButtonUp(0))
        {
            int        bestKey  = -1;
            float      bestDist = float.MaxValue;
            BattleUnit swapWith = null;

            foreach (int k in _playerKeys)
            {
                float d = Vector3.Distance(_dragUnit.transform.position, _hexPos[k]);
                if (d >= bestDist) continue;

                if (_hexOccupied.TryGetValue(k, out BattleUnit occ) && occ != _dragUnit)
                { bestDist = d; bestKey = k; swapWith = occ; }
                else if (!_hexOccupied.ContainsKey(k))
                { bestDist = d; bestKey = k; swapWith = null; }
            }

            int snapKey = bestKey >= 0 ? bestKey : _dragFromKey;

            if (swapWith != null && snapKey != _dragFromKey)
            {
                swapWith.transform.position = _hexPos[_dragFromKey] + Vector3.up * 0.1f;
                _hexOccupied[_dragFromKey]  = swapWith;
                _unitHex[swapWith]          = _dragFromKey;
                swapWith.CurrentHexKey      = _dragFromKey;
            }

            _dragUnit.transform.position = _hexPos[snapKey] + Vector3.up * 0.1f;
            _hexOccupied[snapKey]   = _dragUnit;
            _unitHex[_dragUnit]     = snapKey;
            _dragUnit.CurrentHexKey = snapKey;

            SetHexHighlight(_dragFromKey, false);
            _dragUnit    = null;
            _dragFromKey = -1;
        }
    }

    void SetHexHighlight(int key, bool on)
    {
        if (!_hexGOs.TryGetValue(key, out GameObject go)) return;
        var mr = go.GetComponent<MeshRenderer>();
        if (mr == null) return;
        bool isPlayer = _playerKeySet.Contains(key);
        Color col = on ? new Color(0.35f, 0.65f, 1f)
                       : (isPlayer ? new Color(0.18f, 0.42f, 0.82f)
                                   : new Color(0.48f, 0.40f, 0.28f));
        mr.material.color = col;
    }

    // ── Screen shake ──────────────────────────────────────────────────────────

    public static void Shake(float mag, float dur)
    {
        if (Instance != null) Instance.StartCoroutine(Instance.DoShake(mag, dur));
    }

    IEnumerator DoShake(float mag, float dur)
    {
        float t = 0;
        while (t < dur && BattleCam != null)
        {
            t += Time.deltaTime;
            float f = 1f - t / dur;
            BattleCam.transform.position = _camRestPos + new Vector3(
                Random.Range(-mag, mag) * f,
                Random.Range(-mag, mag) * f, 0f);
            yield return null;
        }
        if (BattleCam != null) BattleCam.transform.position = _camRestPos;
    }

    // ── Floating damage numbers ───────────────────────────────────────────────

    public static void SpawnDamageNumber(Vector3 worldPos, float dmg)
    {
        if (Instance == null) return;
        Instance.StartCoroutine(Instance.FloatDamage(worldPos, dmg));
    }

    IEnumerator FloatDamage(Vector3 pos, float dmg)
    {
        var go = new GameObject("DmgNum");
        go.transform.position = pos;
        var tm = go.AddComponent<TextMesh>();
        tm.text = $"-{Mathf.RoundToInt(dmg)}"; tm.fontSize = 44; tm.characterSize = 0.055f;
        tm.fontStyle = FontStyle.Bold; tm.anchor = TextAnchor.MiddleCenter;
        tm.color = new Color(1f, 0.30f, 0.10f);

        float dur = 0.75f, t = 0;
        Color base_ = tm.color;
        while (t < dur && go != null)
        {
            t += Time.deltaTime;
            go.transform.position = pos + Vector3.up * (t * 1.8f);
            if (BattleCam != null)
                go.transform.rotation = Quaternion.LookRotation(-BattleCam.transform.forward, BattleCam.transform.up);
            tm.color = new Color(base_.r, base_.g, base_.b, 1f - t / dur);
            yield return null;
        }
        if (go != null) Destroy(go);
    }

    // ── Result ────────────────────────────────────────────────────────────────

    void ShowResult(bool won)
    {
        _statusText.text     = won ? "VICTORY!" : "DEFEAT!";
        _statusText.color    = won ? new Color(0.30f, 1f, 0.40f) : new Color(1f, 0.18f, 0.18f);
        _statusText.fontSize = 80;
        _statusText.gameObject.SetActive(true);
        Shake(won ? 0.40f : 0.55f, 0.50f);
    }

    void Conclude()
    {
        StopAllCoroutines();
        Instance  = null;
        BattleCam = null;
        bool won  = BattleContext.AttackerWon;
        var cb    = _onComplete;
        Destroy(gameObject);
        cb?.Invoke(won);
    }

    // ── Static hex helpers for BattleUnit ────────────────────────────────────

    public static Vector3 GetHexPos(int key)
    {
        if (Instance == null || !Instance._hexPos.TryGetValue(key, out Vector3 p)) return Vector3.zero;
        return p;
    }

    public static void ReleaseHex(int key)
    {
        if (Instance == null) return;
        if (Instance._hexOccupied.TryGetValue(key, out BattleUnit u))
        {
            Instance._hexOccupied.Remove(key);
            Instance._unitHex.Remove(u);
        }
    }

    public static void OccupyHex(int key, BattleUnit unit)
    {
        if (Instance == null) return;
        Instance._hexOccupied[key] = unit;
        Instance._unitHex[unit]    = key;
    }

    public static BattleUnit GetHexOccupant(int key)
    {
        if (Instance == null) return null;
        Instance._hexOccupied.TryGetValue(key, out BattleUnit u);
        return u;
    }

    public static List<int> GetNeighborKeys(int key)
    {
        if (Instance == null) return new List<int>();
        Instance._hexNeighbors.TryGetValue(key, out var nbs);
        return nbs ?? new List<int>();
    }

    public static int HexDistance(int a, int b)
    {
        if (a == b) return 0;
        if (Instance == null) return int.MaxValue / 2;
        if (Instance._hexDist.TryGetValue((a, b), out int d)) return d;
        return int.MaxValue / 2;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    void RefreshInfo()
    {
        // R5 — counts split melee vs ranged, summing live MEN (regiment headcount), not entries.
        int aS=0,aA=0,dS=0,dA=0;
        foreach (var u in _attackers) if (u!=null&&!u.IsDead)
            { if (IsRangedType(u.Data.Type)) aA+=u.LiveMen; else aS+=u.LiveMen; }
        foreach (var u in _defenders) if (u!=null&&!u.IsDead)
            { if (IsRangedType(u.Data.Type)) dA+=u.LiveMen; else dS+=u.LiveMen; }
        if (_atkInfo) _atkInfo.text = $"Melee: {aS}   Ranged: {aA}";
        if (_defInfo) _defInfo.text = $"Melee: {dS}   Ranged: {dA}";
    }

    bool HasAlive(List<BattleUnit> list)
    {
        foreach (var u in list) if (u!=null&&!u.IsDead) return true;
        return false;
    }

    List<UnitData> FilterByType(List<UnitData> src, UnitData.UnitType t)
    {
        var out_ = new List<UnitData>();
        foreach (var u in src) if (u.Type == t) out_.Add(u);
        return out_;
    }

    // R4 — ranged = Archer/Siege/Mage; everything else is melee.
    public static bool IsRangedType(UnitData.UnitType t) =>
        t == UnitData.UnitType.Archer || t == UnitData.UnitType.Siege || t == UnitData.UnitType.Mage;

    List<UnitData> FilterByRanged(List<UnitData> src, bool ranged)
    {
        var out_ = new List<UnitData>();
        foreach (var u in src) if (IsRangedType(u.Type) == ranged) out_.Add(u);
        return out_;
    }

    Text UILabel(GameObject parent, Font font, string text,
                 Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size,
                 int fontSize, FontStyle style, Color col)
    {
        var go = new GameObject(text.Length > 20 ? text.Substring(0, 20) : text);
        go.transform.SetParent(parent.transform, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = anchor; rt.anchorMax = anchor;
        rt.pivot = pivot; rt.anchoredPosition = pos; rt.sizeDelta = size;
        var t = go.AddComponent<Text>();
        // Parchment fonts; the battle banner keeps its dark scrim over the live 3D fight.
        t.text = text; t.font = (fontSize >= 20 || style == FontStyle.Bold) ? ParchmentTheme.TitleFont : ParchmentTheme.BodyFont; t.fontSize = fontSize;
        t.fontStyle = style; t.alignment = TextAnchor.UpperCenter; t.color = col;
        go.AddComponent<Shadow>().effectColor = new Color(0,0,0,0.9f);
        return t;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        BattleCam = null;
        if (_mainCam != null) { _mainCam.enabled = true; _mainCam = null; }
        if (_battleCanvasGO != null) { Destroy(_battleCanvasGO); _battleCanvasGO = null; }
    }

    static Material MakeMat(Color c)
    {
        var m = new Material(Shader.Find("Unlit/Color") ?? Shader.Find("Standard"));
        m.color = c;
        return m;
    }
}
