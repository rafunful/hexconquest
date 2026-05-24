using UnityEngine;
using UnityEngine.EventSystems;
using System.Collections.Generic;

public enum ResourceType    { Empty, Wheat, Tree, Rock }
public enum TerritoryType   { Land, Ocean, Lake, River }

/// <summary>
/// One Voronoi territory.  Stores territory state and all its visuals.
/// SetType() (re-)builds the face mesh so the tile can be reclassified after construction.
/// </summary>
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider))]
public class HexTile : MonoBehaviour
{
    // ── Public state ──────────────────────────────────────────────────────────
    public int           Index         { get; private set; }
    public List<HexTile> Neighbors     { get; private set; } = new List<HexTile>();

    // Classification
    public TerritoryType Type          { get; private set; } = TerritoryType.Land;
    public bool          IsFord        { get; private set; }
    public bool          IsPassable    => Type == TerritoryType.Land || IsFord;

    // Territory group (set by HexGrid after grouping pass)
    public int           GroupIndex    { get; private set; } = -1;
    public TerritoryGroup Group        { get; private set; }

    // Lake body (set by HexGrid after lake-body formation pass)
    public LakeBody      LakeBody      { get; private set; }

    // Territory data
    public bool         IsOwned        { get; private set; }
    public bool         HasCastle      { get; private set; }
    public bool         HasBeast       { get; private set; }
    public ResourceType Resource       { get; private set; } = ResourceType.Empty;
    public int          ResourceValue  { get; private set; }

    // Map-space site (0…mapW, 0…mapH) used for continent noise
    public Vector2 MapSite { get; private set; }

    /// <summary>Polygon vertices in world XZ space (Y = 0).</summary>
    public Vector3[] WorldPoly { get; private set; }

    // Hex grid coordinates (set by InitHex)
    public int HexCol { get; private set; }
    public int HexRow { get; private set; }

    // Legacy aliases
    public int Q => Index;
    public int R => 0;

    // ── Private ───────────────────────────────────────────────────────────────
    private Vector3[] _localPoly;    // stored for SetType rebuilds

    private MeshRenderer _faceRenderer;
    private Material     _faceMat;
    private GameObject   _faceGO;

    private static Material s_darkBorder;

    private GameObject   _sideGO;

    private LineRenderer _selectionLine;
    private LineRenderer _wallLine;
    private GameObject   _resourceIconGO;
    private GameObject   _castleVisualGO;
    private GameObject   _beastVisualGO;
    private Color        _currentTint = Color.white;

    private static readonly Color[] TerrainPalette =
    {
        new Color(0.42f, 0.66f, 0.34f),
        new Color(0.54f, 0.69f, 0.38f),
        new Color(0.36f, 0.58f, 0.28f),
        new Color(0.65f, 0.72f, 0.44f),
        new Color(0.68f, 0.63f, 0.42f),
        new Color(0.52f, 0.57f, 0.52f),
        new Color(0.45f, 0.52f, 0.60f),
        new Color(0.38f, 0.55f, 0.45f),
        new Color(0.70f, 0.55f, 0.35f),
        new Color(0.30f, 0.48f, 0.30f),
    };

    // ── Initialisation ────────────────────────────────────────────────────────

    public void Init(int index, VoronoiGen.Cell cell, float mapW, float mapH)
    {
        Index   = index;
        MapSite = cell.site;

        if (s_darkBorder == null)
            s_darkBorder = MakeMat(new Color(0.06f, 0.09f, 0.06f));

        // Per-territory terrain colour
        var rng  = new System.Random(index * 2053 + 17);
        _faceMat = MakeMat(TerrainPalette[rng.Next(TerrainPalette.Length)]);

        int N = cell.polygon.Count;
        _localPoly = new Vector3[N];
        for (int i = 0; i < N; i++)
            _localPoly[i] = new Vector3(
                cell.polygon[i].x - mapW * 0.5f - transform.position.x,
                0f,
                cell.polygon[i].y - mapH * 0.5f - transform.position.z);

        // Cache world-space polygon for border detection
        WorldPoly = new Vector3[N];
        for (int i = 0; i < N; i++)
            WorldPoly[i] = transform.position + _localPoly[i];

        // Border mesh (full-size, Y=0, used for MeshCollider)
        var borderMesh = BuildFanMesh(_localPoly, 0f);
        GetComponent<MeshFilter>().sharedMesh       = borderMesh;
        GetComponent<MeshRenderer>().sharedMaterial = s_darkBorder;
        GetComponent<MeshCollider>().sharedMesh     = borderMesh;

        // Default face mesh: land
        RebuildFace(0.88f, 0.05f, true, _faceMat);
    }

    /// <summary>
    /// Initialises a regular pointy-top hexagon tile.  Replaces the old Voronoi Init().
    /// </summary>
    public void InitHex(int index, int col, int row, float radius, float mapW, float mapH)
    {
        Index  = index;
        HexCol = col;
        HexRow = row;

        // MapSite in [0..mapW] × [0..mapH] for continent noise
        MapSite = new Vector2(
            transform.position.x + mapW * 0.5f,
            transform.position.z + mapH * 0.5f);

        if (s_darkBorder == null)
            s_darkBorder = MakeMat(new Color(0.06f, 0.09f, 0.06f));

        // Neutral grey until TerritoryGroup assigns a colour
        _currentTint = new Color(0.45f, 0.48f, 0.42f);
        _faceMat = MakeTexMat(HexTileArt.Grass(), _currentTint);

        // Pointy-top hexagon: vertex i is at angle (90 - i*60)°
        _localPoly = new Vector3[6];
        WorldPoly  = new Vector3[6];
        for (int i = 0; i < 6; i++)
        {
            float angle = (90f - i * 60f) * Mathf.Deg2Rad;
            float px = radius * Mathf.Cos(angle);
            float pz = radius * Mathf.Sin(angle);
            _localPoly[i] = new Vector3(px, 0f, pz);
            WorldPoly[i]  = transform.position + _localPoly[i];
        }

        // Border (full hex, Y=0 — dark grout / visual mesh)
        var borderMesh = BuildFanMesh(_localPoly, 0f);
        GetComponent<MeshFilter>().sharedMesh       = borderMesh;
        GetComponent<MeshRenderer>().sharedMaterial = s_darkBorder;
        // Collider uses a thin slab (Y = -0.05 … +0.15) so Physics.Raycast works
        // reliably — a perfectly flat mesh has zero Y-extent AABB, which PhysX rejects.
        GetComponent<MeshCollider>().sharedMesh     = BuildHitSlab(_localPoly);

        // Default face (land colours applied later by TerritoryGroup)
        RebuildFace(0.92f, 0.05f, false, _faceMat);
    }

    /// <summary>
    /// Updates the hex face colour without rebuilding any meshes.
    /// Called by TerritoryGroup to apply per-hex colour variation.
    /// Uses an Unlit/Color material so the territory colour shows regardless of scene lighting.
    /// </summary>
    public void SetTerritoryColor(Color color)
    {
        _currentTint = color;
        if (_faceMat != null)
        {
            _faceMat.color = color;
            _faceMat.mainTexture = HexTileArt.ForResource(Resource);
            _faceMat.mainTextureScale = new Vector2(2f, 2f);
        }
    }

    /// <summary>
    /// Hides the per-hex side extrusion so the parent TerritoryGroup's
    /// merged cliff takes visual priority.
    /// </summary>
    public void HideSideExtrusion()
    {
        if (_sideGO != null) _sideGO.SetActive(false);
    }

    /// <summary>
    /// Called when this hex joins a TerritoryGroup.
    /// Tints the dark border mesh to a slightly darker shade of the group colour
    /// (eliminates ugly black grout lines; the narrow gap between 96%-scale faces
    /// gives a subtle hint that individual hexes exist beneath the region).
    /// Also rebuilds the face at 96% scale to narrow that gap.
    /// MeshCollider is intentionally left enabled so clicks still register.
    /// </summary>
    public void OnJoinGroup(Color groupColor)
    {
        GetComponent<MeshRenderer>().sharedMaterial = MakeMat(
            new Color(groupColor.r * 0.62f, groupColor.g * 0.62f, groupColor.b * 0.62f));
        RebuildFace(0.985f, 0.05f, false, _faceMat);
    }

    public void SetNeighbors(List<HexTile> nb) => Neighbors = nb;

    public void SetGroupIndex(int idx) { GroupIndex = idx; }
    public void SetGroup(TerritoryGroup g) { Group = g; }
    public void SetLakeBody(LakeBody lb)   { LakeBody = lb; }

    /// <summary>
    /// Styles this lake tile for membership in a LakeBody — seamless water surface
    /// with no dark grout between adjacent lake hexes.
    /// </summary>
    public void SetLakeBodyStyle()
    {
        var waterColor = MakeTexMat(HexTileArt.Lake(), new Color(0.22f, 0.60f, 0.88f));
        // Border mesh same colour as face → no visible dark grout
        GetComponent<MeshRenderer>().sharedMaterial = waterColor;
        // Full-size face covers the border area completely at Y=+0.02
        RebuildFace(1.0f, 0.02f, false, waterColor);
    }
    public void SetFord(bool ford)
    {
        IsFord = ford;
        if (Type == TerritoryType.River) SetType(TerritoryType.River); // rebuild visuals
    }

    /// <summary>
    /// Hides the individual tile face, border backdrop, and side extrusion so the
    /// TerritoryGroup visual takes over.  Keeps castle / resource / selection child
    /// GOs active.  Also disables the MeshCollider so only the group face catches clicks.
    /// </summary>
    public void SuppressVisuals()
    {
        GetComponent<MeshRenderer>().enabled = false;
        if (_faceGO  != null) _faceGO.SetActive(false);
        if (_sideGO  != null) _sideGO.SetActive(false);
        var col = GetComponent<MeshCollider>();
        if (col != null) col.enabled = false;
    }

    // ── Territory type ────────────────────────────────────────────────────────

    public void SetType(TerritoryType type)
    {
        Type = type;
        if (_sideGO != null) { Destroy(_sideGO); _sideGO = null; }

        switch (type)
        {
            case TerritoryType.Land:
                GetComponent<MeshRenderer>().sharedMaterial = s_darkBorder;
                // 92 % scale keeps crisp hex edges; no Chaikin (regular hexagons stay sharp)
                RebuildFace(0.92f, 0.05f, false, _faceMat);
                BuildSideExtrusion(_localPoly, 0f, -0.22f);
                break;

            case TerritoryType.Ocean:
                // Seamless ocean: border and face share the same deep-blue colour
                GetComponent<MeshRenderer>().sharedMaterial = MakeMat(new Color(0.06f, 0.14f, 0.42f));
                RebuildFace(1.02f, -0.02f, false,
                    MakeTexMat(HexTileArt.Ocean(), new Color(0.09f, 0.20f, 0.52f)));
                if (_resourceIconGO != null) { Destroy(_resourceIconGO); _resourceIconGO = null; }
                break;

            case TerritoryType.Lake:
                GetComponent<MeshRenderer>().sharedMaterial = MakeMat(new Color(0.08f, 0.25f, 0.55f));
                RebuildFace(0.92f, 0.02f, false,
                    MakeTexMat(HexTileArt.Lake(), new Color(0.22f, 0.60f, 0.88f)));
                if (_resourceIconGO != null) { Destroy(_resourceIconGO); _resourceIconGO = null; }
                break;

            case TerritoryType.River:
                // Narrow impassable water channel — same blue as lake but slightly lighter.
                // Ford tiles (IsFord = true) are marked with a sandy tint.
                GetComponent<MeshRenderer>().sharedMaterial = MakeMat(IsFord
                    ? new Color(0.58f, 0.52f, 0.32f)
                    : new Color(0.06f, 0.20f, 0.50f));
                RebuildFace(0.94f, 0.01f, false, IsFord
                    ? MakeTexMat(HexTileArt.Grass(),  new Color(0.72f, 0.66f, 0.44f))
                    : MakeTexMat(HexTileArt.Lake(),   new Color(0.16f, 0.46f, 0.80f)));
                if (_resourceIconGO != null) { Destroy(_resourceIconGO); _resourceIconGO = null; }
                break;
        }
    }

    /// <summary>
    /// Recolours this ocean tile based on isometric depth.
    /// t=0 → far/NW edge (darkest), t=1 → near/SE edge (lightest).
    /// </summary>
    public void ApplyOceanDepth(float t)
    {
        var borderCol = Color.Lerp(new Color(0.03f, 0.07f, 0.24f), new Color(0.08f, 0.18f, 0.46f), t);
        var faceCol   = Color.Lerp(new Color(0.05f, 0.12f, 0.34f), new Color(0.12f, 0.26f, 0.60f), t);
        GetComponent<MeshRenderer>().sharedMaterial = MakeMat(borderCol);
        if (_faceRenderer != null)
            _faceRenderer.sharedMaterial = MakeTexMat(HexTileArt.Ocean(), faceCol);
    }

    // ── State setters ─────────────────────────────────────────────────────────

    public void SetOwned(bool owned) => IsOwned = owned;

    public void SetCastle(bool hasCastle)
    {
        HasCastle = hasCastle;
        if (hasCastle) { if (_castleVisualGO == null) BuildCastleVisual(); }
        else           { if (_castleVisualGO != null) { Destroy(_castleVisualGO); _castleVisualGO = null; } }
    }

    public void SetResource(ResourceType t, int value)
    {
        Resource      = t;
        ResourceValue = value;
        if (_resourceIconGO != null) { Destroy(_resourceIconGO); _resourceIconGO = null; }
        if (t != ResourceType.Empty) BuildResourceIcon(t);
        // Refresh face texture to match the resource type
        if (_faceMat != null && _faceMat.HasProperty("_MainTex"))
            _faceMat.mainTexture = HexTileArt.ForResource(t);
    }

    public void SetSelected(bool selected)
    {
        if (selected) ShowSelectionLine();
        else          HideSelectionLine();
    }

    public void ShowWall(bool show)
    {
        if (show && _wallLine == null)   BuildWallVisual();
        if (!show && _wallLine != null)  { Destroy(_wallLine.gameObject); _wallLine = null; }
    }

    public void SetBeast(bool hasBeast)
    {
        HasBeast = hasBeast;
        if (hasBeast)
        {
            if (_beastVisualGO == null) BuildBeastVisual();
        }
        else
        {
            if (_beastVisualGO != null) { Destroy(_beastVisualGO); _beastVisualGO = null; }
        }
    }

    public void SetHighlight(bool on) { } // legacy stub

    // ── Face mesh rebuild ─────────────────────────────────────────────────────

    void RebuildFace(float scale, float yOff, bool smooth, Material mat)
    {
        if (_faceGO != null) Destroy(_faceGO);
        _faceGO = new GameObject("Face");
        _faceGO.transform.SetParent(transform, false);

        var poly = ScalePoly(_localPoly, scale);
        if (smooth) poly = Chaikin(poly, 2);
        _faceGO.AddComponent<MeshFilter>().sharedMesh = BuildFanMesh(poly, yOff);
        _faceRenderer = _faceGO.AddComponent<MeshRenderer>();
        _faceRenderer.sharedMaterial = mat;
    }

    // ── Visuals ───────────────────────────────────────────────────────────────

    void ShowSelectionLine()
    {
        if (_selectionLine == null)
        {
            var go = new GameObject("SelLine");
            go.transform.SetParent(transform, false);
            _selectionLine = go.AddComponent<LineRenderer>();
            _selectionLine.useWorldSpace   = true;
            _selectionLine.loop            = true;
            _selectionLine.widthMultiplier = 0.14f;
            _selectionLine.sortingOrder    = 5;
            var mat = MakeMat(new Color(1f, 0.88f, 0f));
            mat.renderQueue = 3100;
            _selectionLine.sharedMaterial  = mat;
            int N = WorldPoly.Length;
            _selectionLine.positionCount = N;
            for (int i = 0; i < N; i++)
                _selectionLine.SetPosition(i, WorldPoly[i] + Vector3.up * 0.18f);
        }
        _selectionLine.gameObject.SetActive(true);
    }

    void HideSelectionLine()
    {
        if (_selectionLine != null) _selectionLine.gameObject.SetActive(false);
    }

    void BuildResourceIcon(ResourceType type)
    {
        _resourceIconGO = new GameObject("ResIcon");
        _resourceIconGO.transform.SetParent(transform, false);
        _resourceIconGO.transform.localPosition = new Vector3(0f, 0.35f, 0f);

        Color col; PrimitiveType pt; Vector3 scale;
        switch (type)
        {
            case ResourceType.Wheat:
                col = new Color(1.0f, 0.85f, 0.10f); pt = PrimitiveType.Sphere;
                scale = new Vector3(0.28f, 0.14f, 0.28f); break;
            case ResourceType.Tree:
                col = new Color(0.12f, 0.52f, 0.12f); pt = PrimitiveType.Cylinder;
                scale = new Vector3(0.18f, 0.28f, 0.18f); break;
            default: // Rock
                col = new Color(0.55f, 0.55f, 0.58f); pt = PrimitiveType.Sphere;
                scale = new Vector3(0.24f, 0.20f, 0.24f); break;
        }
        AddPrim(_resourceIconGO, pt, Vector3.zero, scale, col);
    }

    void BuildCastleVisual()
    {
        _castleVisualGO = new GameObject("Castle");
        _castleVisualGO.transform.SetParent(transform, false);
        AddPrim(_castleVisualGO, PrimitiveType.Cube,
                new Vector3(0f,0.28f,0f), new Vector3(0.55f,0.22f,0.55f), new Color(0.68f,0.62f,0.52f));
        AddPrim(_castleVisualGO, PrimitiveType.Cube,
                new Vector3(0f,0.60f,0f), new Vector3(0.30f,0.40f,0.30f), new Color(0.58f,0.52f,0.42f));
        float hw = 0.10f;
        foreach (var c in new[]{new Vector3(hw,0.90f,hw),new Vector3(-hw,0.90f,hw),
                                 new Vector3(hw,0.90f,-hw),new Vector3(-hw,0.90f,-hw)})
            AddPrim(_castleVisualGO, PrimitiveType.Cube, c, new Vector3(0.10f,0.12f,0.10f),
                    new Color(0.50f,0.45f,0.36f));
        AddPrim(_castleVisualGO, PrimitiveType.Sphere,
                new Vector3(0f,1.04f,0f), new Vector3(0.10f,0.10f,0.10f), new Color(0.85f,0.15f,0.15f));
    }

    void BuildBeastVisual()
    {
        _beastVisualGO = new GameObject("Beast");
        _beastVisualGO.transform.SetParent(transform, false);
        _beastVisualGO.transform.localPosition = new Vector3(0f, 0.55f, 0f);
        var anim = _beastVisualGO.AddComponent<DirectionalSpriteAnimator>();
        anim.CharacterName = "Monster";
    }

    void BuildWallVisual()
    {
        var go = new GameObject("Wall");
        go.transform.SetParent(transform, false);
        _wallLine = go.AddComponent<LineRenderer>();
        _wallLine.useWorldSpace   = true;
        _wallLine.loop            = true;
        _wallLine.widthMultiplier = 0.20f;
        _wallLine.sortingOrder    = 2;
        _wallLine.sharedMaterial  = MakeMat(new Color(0.60f,0.57f,0.49f));
        int N = WorldPoly.Length;
        _wallLine.positionCount = N;
        for (int i = 0; i < N; i++)
            _wallLine.SetPosition(i, WorldPoly[i] + Vector3.up * 0.38f);
    }

    void AddPrim(GameObject parent, PrimitiveType t, Vector3 pos, Vector3 scale, Color col)
    {
        var go = GameObject.CreatePrimitive(t);
        go.transform.SetParent(parent.transform, false);
        go.transform.localPosition = pos;
        go.transform.localScale    = scale;
        Destroy(go.GetComponent<Collider>());
        go.GetComponent<Renderer>().sharedMaterial = MakeMat(col);
    }

    // ── Click ─────────────────────────────────────────────────────────────────

    void OnMouseDown()
    {
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
        GameManager.Instance?.OnTileClicked(this);
    }

    // ── Side extrusion (isometric depth illusion) ────────────────────────────

    /// <summary>
    /// Builds quad-strip side walls from topY down to bottomY around <paramref name="poly"/>.
    /// Edges facing the iso-light direction (NW in world ≈ (-1,0,-1)) are shaded lighter;
    /// back-facing edges are darker — giving a two-tone left/right face.
    /// </summary>
    void BuildSideExtrusion(Vector3[] poly, float topY, float bottomY)
    {
        if (_sideGO != null) Destroy(_sideGO);
        _sideGO = new GameObject("Sides");
        _sideGO.transform.SetParent(transform, false);

        int N = poly.Length;
        // Iso camera at Euler(30,45,0) looks from NE; light comes from upper-left (NW world).
        var litDir = new Vector3(-1f, 0f, -1f).normalized;

        var lightVerts = new List<Vector3>();
        var lightTris  = new List<int>();
        var darkVerts  = new List<Vector3>();
        var darkTris   = new List<int>();

        for (int i = 0; i < N; i++)
        {
            int j = (i + 1) % N;
            var A = new Vector3(poly[i].x, topY,    poly[i].z);
            var B = new Vector3(poly[j].x, topY,    poly[j].z);
            var C = new Vector3(poly[j].x, bottomY, poly[j].z);
            var D = new Vector3(poly[i].x, bottomY, poly[i].z);

            // Outward XZ normal for this edge (rotate edge direction 90° CW)
            var edgeDir = new Vector3(B.x - A.x, 0f, B.z - A.z).normalized;
            var norm    = new Vector3(edgeDir.z, 0f, -edgeDir.x);
            bool lit    = Vector3.Dot(norm, litDir) >= 0f;

            var vl = lit ? lightVerts : darkVerts;
            var tl = lit ? lightTris  : darkTris;
            int vi = vl.Count;
            vl.Add(A); vl.Add(B); vl.Add(C); vl.Add(D);
            tl.Add(vi); tl.Add(vi+1); tl.Add(vi+2);
            tl.Add(vi); tl.Add(vi+2); tl.Add(vi+3);
        }

        Color bc = _faceMat.color;
        SpawnSideGroup(lightVerts, lightTris, new Color(bc.r*0.56f, bc.g*0.56f, bc.b*0.56f));
        SpawnSideGroup(darkVerts,  darkTris,  new Color(bc.r*0.36f, bc.g*0.36f, bc.b*0.36f));
    }

    void SpawnSideGroup(List<Vector3> verts, List<int> tris, Color col)
    {
        if (verts.Count == 0) return;
        var go = new GameObject("SideGroup");
        go.transform.SetParent(_sideGO.transform, false);
        var mesh = new Mesh();
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = MakeMat(col);
    }

    // ── Mesh helpers ──────────────────────────────────────────────────────────

    static Mesh BuildFanMesh(Vector3[] poly, float y)
    {
        int N = poly.Length;
        if (N < 3) return new Mesh();
        var c = Vector3.zero;
        foreach (var v in poly) c += v;
        c = new Vector3(c.x / N, y, c.z / N);
        var verts = new Vector3[N + 1]; verts[0] = c;
        for (int i = 0; i < N; i++) verts[i+1] = new Vector3(poly[i].x, y, poly[i].z);
        var tris = new int[N * 3];
        // CW winding from above → normal points +Y → visible to camera looking down.
        for (int i = 0; i < N; i++)
        { tris[i*3]=0; tris[i*3+1]=i+1; tris[i*3+2]=(i+1)%N+1; }

        // UV coords: project XZ relative to centroid, normalised by bounding radius
        float maxR = 0.001f;
        float cx = c.x, cz = c.z;
        foreach (var v in poly) maxR = Mathf.Max(maxR, Mathf.Sqrt((v.x-cx)*(v.x-cx)+(v.z-cz)*(v.z-cz)));
        var uvs = new Vector2[N + 1];
        uvs[0] = new Vector2(0.5f, 0.5f);
        for (int i = 0; i < N; i++)
            uvs[i+1] = new Vector2((poly[i].x - cx) / (2f * maxR) + 0.5f,
                                   (poly[i].z - cz) / (2f * maxR) + 0.5f);

        var m = new Mesh(); m.vertices=verts; m.triangles=tris; m.uv=uvs;
        m.RecalculateNormals(); m.RecalculateBounds(); return m;
    }

    static Vector3[] ScalePoly(Vector3[] poly, float s)
    {
        var c = Vector3.zero;
        foreach (var v in poly) c += v;
        c /= poly.Length;
        var r = new Vector3[poly.Length];
        for (int i = 0; i < poly.Length; i++) r[i] = c + (poly[i]-c)*s;
        return r;
    }

    static Vector3[] Chaikin(Vector3[] poly, int passes)
    {
        var pts = new List<Vector3>(poly);
        for (int p = 0; p < passes; p++)
        {
            var next = new List<Vector3>(pts.Count * 2);
            int N = pts.Count;
            for (int i = 0; i < N; i++)
            { next.Add(Vector3.Lerp(pts[i],pts[(i+1)%N],0.25f));
              next.Add(Vector3.Lerp(pts[i],pts[(i+1)%N],0.75f)); }
            pts = next;
        }
        return pts.ToArray();
    }

    /// <summary>
    /// Creates a thin hex prism (bottom at <c>yBot</c>, top at <c>yTop</c>) so the
    /// MeshCollider has non-zero Y bounds and Physics.Raycast works reliably.
    /// Two back-to-back fan meshes share no side faces — only the AABB height matters.
    /// </summary>
    static Mesh BuildHitSlab(Vector3[] poly, float yBot = -0.05f, float yTop = 0.15f)
    {
        int N = poly.Length;
        var verts = new Vector3[2 * (N + 1)];
        var tris  = new int[2 * N * 3];

        Vector3 c = Vector3.zero;
        foreach (var v in poly) c += v;
        c /= N;

        for (int face = 0; face < 2; face++)
        {
            float y  = face == 0 ? yBot : yTop;
            int   vo = face * (N + 1);
            verts[vo] = new Vector3(c.x, y, c.z);
            for (int i = 0; i < N; i++)
                verts[vo + i + 1] = new Vector3(poly[i].x, y, poly[i].z);

            int to = face * N * 3;
            for (int i = 0; i < N; i++)
            {
                tris[to + i*3] = vo;
                if (face == 1)
                {
                    // Top face: reversed winding so normal points UP (+Y) — visible to
                    // the downward ray from the isometric camera above.
                    tris[to + i*3 + 1] = vo + i + 1;
                    tris[to + i*3 + 2] = vo + (i + 1) % N + 1;
                }
                else
                {
                    tris[to + i*3 + 1] = vo + (i + 1) % N + 1;
                    tris[to + i*3 + 2] = vo + i + 1;
                }
            }
        }

        var m = new Mesh();
        m.vertices  = verts;
        m.triangles = tris;
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    static Material MakeMat(Color c)
    {
        var m = new Material(Shader.Find("Unlit/Color") ?? Shader.Find("Standard"));
        m.color = c; return m;
    }

    /// <summary>
    /// Creates a Standard shader material that multiplies a pixel-art texture by the
    /// given tint colour.  Metallic and smoothness are zeroed so the surface looks flat
    /// (no specular highlights) while still being affected by ambient scene lighting.
    /// Texture tiling of 2 repeats the 16×16 pattern twice across each hex face.
    /// </summary>
    static Material MakeTexMat(Texture2D tex, Color tint)
    {
        var m = new Material(Shader.Find("Standard"));
        m.color          = tint;
        m.mainTexture    = tex;
        m.mainTextureScale = new Vector2(2f, 2f);
        m.SetFloat("_Metallic",    0f);
        m.SetFloat("_Glossiness",  0f);
        return m;
    }
}
