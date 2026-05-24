using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// A claimable territory formed by 4–9 merged regular hex tiles.
/// Each unowned territory holds a Garrison of archers and swordsmen that
/// must be defeated in the auto-battler before the territory can be claimed.
///
/// Visual role of each layer:
///   Individual hex faces  — coloured with the territory tint (slight per-hex variation)
///                           and remain visible and individually clickable.
///   TerritoryGroup border — thin LineRenderer tracing the outer perimeter, always shown
///                           in a dark shade; turns yellow when selected.
///   TerritoryGroup sides  — quad-strip cliff from Y=0 down to Y=-0.25 around the outer
///                           perimeter, two-tone NW/SE shading for the isometric depth cue.
///
/// No filled top-face mesh is added here; the hex tiles themselves provide the top surface.
/// No MeshCollider — clicks are caught by individual HexTile colliders and routed here
/// via GameManager.OnGroupClicked().
/// </summary>
public class TerritoryGroup : MonoBehaviour
{
    // ── Public state ──────────────────────────────────────────────────────────
    public int            Index    { get; private set; }
    public List<HexTile>  Members  { get; private set; }
    public bool           IsOwned  { get; private set; }
    public bool           HasCastle { get; private set; }
    public bool           HasBeast  { get; private set; }
    public HexTile        BeastTile { get; private set; }

    /// <summary>Defending units.  HP is persistent across battles.</summary>
    public List<UnitData> Garrison { get; private set; } = new List<UnitData>();

    /// <summary>Outer polygon of the merged territory in world XZ space.</summary>
    public Vector3[] Outline { get; private set; }

    // ── Palette (public for HexGrid graph-colouring pass) ────────────────────
    // 12 distinct shades of green so adjacent groups are always distinguishable.
    public static readonly Color[] Palette = new Color[]
    {
        new Color(0.12f, 0.50f, 0.16f),   //  0  forest green
        new Color(0.40f, 0.76f, 0.22f),   //  1  lime green
        new Color(0.08f, 0.38f, 0.18f),   //  2  hunter green
        new Color(0.52f, 0.68f, 0.44f),   //  3  sage green
        new Color(0.06f, 0.68f, 0.34f),   //  4  emerald green
        new Color(0.55f, 0.72f, 0.12f),   //  5  yellow-green
        new Color(0.14f, 0.56f, 0.46f),   //  6  teal-green
        new Color(0.42f, 0.78f, 0.54f),   //  7  mint green
        new Color(0.28f, 0.44f, 0.20f),   //  8  moss green
        new Color(0.22f, 0.62f, 0.28f),   //  9  medium green
        new Color(0.46f, 0.58f, 0.18f),   // 10  olive green
        new Color(0.18f, 0.70f, 0.52f),   // 11  seafoam green
    };

    // ── Private ───────────────────────────────────────────────────────────────
    private Color        _baseColor;
    private GameObject   _sidesRoot;
    private LineRenderer _borderLine;
    private LineRenderer _selLine;
    private LineRenderer _encircledLine;
    private GameObject   _tentGO;

    // ── Initialisation ────────────────────────────────────────────────────────

    /// <summary>
    /// Sets up the territory.  Colours every member hex (with slight variation),
    /// hides each member's individual side extrusion (the group cliff replaces it),
    /// then builds the merged cliff and always-visible border outline.
    /// </summary>
    public void Init(int index, List<HexTile> members, int colorIndex)
    {
        Index     = index;
        Members   = members;
        _baseColor = Palette[Mathf.Clamp(colorIndex, 0, Palette.Length - 1)];

        // Colour member hexes with a slight per-hex brightness variation,
        // then notify each hex it has joined a group so it can:
        //   • tint its dark border mesh to the group colour (kills black grout lines)
        //   • resize its face to 96% (hairline gap = subtle hex hint)
        var rng = new System.Random(index * 7919);
        foreach (var m in members)
        {
            float v = 0.88f + (float)rng.NextDouble() * 0.24f; // ±12% brightness variation
            m.SetTerritoryColor(new Color(
                Mathf.Clamp01(_baseColor.r * v),
                Mathf.Clamp01(_baseColor.g * v),
                Mathf.Clamp01(_baseColor.b * v)));
            m.HideSideExtrusion(); // group provides the cliff; per-hex sides are redundant
            m.OnJoinGroup(_baseColor); // tint border + resize face → no weird interior lines
        }

        Outline = ComputeOutline(members);
        if (Outline == null || Outline.Length < 3) return;

        BuildSides(Outline, _baseColor);
        BuildBorderLine(Outline, _baseColor);

        // Place a beast on a random non-resource member tile
        var rng2 = new System.Random(index * 4973);
        var empty = members.FindAll(m => m.Resource == ResourceType.Empty);
        if (empty.Count > 0)
        {
            BeastTile = empty[rng2.Next(empty.Count)];
            BeastTile.SetBeast(true);
            HasBeast  = true;
        }

        // Generate garrison — slightly stronger than the player's starting army
        var rng3     = new System.Random(index * 3331);
        int swords   = rng3.Next(2, 5);   // 2–4 swordsmen
        int archers  = rng3.Next(1, 4);   // 1–3 archers
        for (int i = 0; i < swords;  i++) Garrison.Add(new UnitData(UnitData.UnitType.Swordsman, 1.3f));
        for (int i = 0; i < archers; i++) Garrison.Add(new UnitData(UnitData.UnitType.Archer,    1.3f));
    }

    // ── Visual builders ───────────────────────────────────────────────────────

    /// <summary>Two-tone isometric cliff around the territory perimeter.</summary>
    void BuildSides(Vector3[] outline, Color baseColor)
    {
        if (_sidesRoot != null) Destroy(_sidesRoot);
        _sidesRoot = new GameObject("Sides");
        _sidesRoot.transform.SetParent(transform, false);

        var litDir     = new Vector3(-1f, 0f, -1f).normalized; // light from NW
        var lightVerts = new List<Vector3>();
        var lightTris  = new List<int>();
        var darkVerts  = new List<Vector3>();
        var darkTris   = new List<int>();

        int N = outline.Length;
        for (int i = 0; i < N; i++)
        {
            int j = (i + 1) % N;
            var A = new Vector3(outline[i].x,  0f,     outline[i].z);
            var B = new Vector3(outline[j].x,  0f,     outline[j].z);
            var C = new Vector3(outline[j].x, -0.25f,  outline[j].z);
            var D = new Vector3(outline[i].x, -0.25f,  outline[i].z);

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

        AddSideGroup(lightVerts, lightTris,
                     new Color(baseColor.r*0.55f, baseColor.g*0.55f, baseColor.b*0.55f));
        AddSideGroup(darkVerts, darkTris,
                     new Color(baseColor.r*0.35f, baseColor.g*0.35f, baseColor.b*0.35f));
    }

    void AddSideGroup(List<Vector3> verts, List<int> tris, Color col)
    {
        if (verts.Count == 0) return;
        var go   = new GameObject("SideGroup");
        go.transform.SetParent(_sidesRoot.transform, false);
        var mesh = new Mesh();
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = MakeMat(col);
    }

    /// <summary>Always-visible thin perimeter line; colour shifts to yellow on selection.</summary>
    void BuildBorderLine(Vector3[] outline, Color baseColor)
    {
        if (_borderLine != null) Destroy(_borderLine.gameObject);

        var go = new GameObject("BorderLine");
        go.transform.SetParent(transform, false);
        _borderLine = go.AddComponent<LineRenderer>();
        _borderLine.useWorldSpace   = true;
        _borderLine.loop            = true;
        _borderLine.widthMultiplier = 0.22f;
        _borderLine.sortingOrder    = 3;
        _borderLine.sharedMaterial  = MakeMat(
            new Color(baseColor.r * 0.40f, baseColor.g * 0.40f, baseColor.b * 0.40f));

        _borderLine.positionCount = outline.Length;
        for (int i = 0; i < outline.Length; i++)
            _borderLine.SetPosition(i, new Vector3(outline[i].x, 0.09f, outline[i].z));
    }

    // ── Outline computation ───────────────────────────────────────────────────

    /// <summary>
    /// Traces the outer boundary of a group of tiles.
    /// For each tile edge, checks whether a group-member neighbour shares that edge
    /// (i.e. the reverse directed edge exists in a neighbour's WorldPoly).
    /// Unshared edges are the outer boundary; they are chained into a polygon loop.
    /// This approach avoids the snap-based dictionary-overwrite bug that occurred with
    /// concave or pinch-point group shapes.
    /// </summary>
    public static Vector3[] ComputeOutline(List<HexTile> tiles)
    {
        const float MATCH_SQ = 0.01f;  // 0.1 WU tolerance — well above float rounding
        var memberSet  = new HashSet<HexTile>(tiles);
        var outerEdges = new List<(Vector3 a, Vector3 b)>();

        foreach (var tile in tiles)
        {
            int N = tile.WorldPoly.Length;
            for (int i = 0; i < N; i++)
            {
                var A = tile.WorldPoly[i];
                var B = tile.WorldPoly[(i + 1) % N];

                // An edge is interior iff a group-member neighbour has the reverse edge (B→A)
                bool interior = false;
                foreach (var nb in tile.Neighbors)
                {
                    if (!memberSet.Contains(nb)) continue;
                    int M = nb.WorldPoly.Length;
                    for (int j = 0; j < M; j++)
                    {
                        var nA = nb.WorldPoly[j];
                        var nB = nb.WorldPoly[(j + 1) % M];
                        if ((nA - B).sqrMagnitude < MATCH_SQ &&
                            (nB - A).sqrMagnitude < MATCH_SQ)
                        { interior = true; break; }
                    }
                    if (interior) break;
                }
                if (!interior) outerEdges.Add((A, B));
            }
        }

        return ChainEdges(outerEdges);
    }

    /// <summary>
    /// Chains a list of directed edges (each edge's B should match the next edge's A)
    /// into a single closed polygon loop.
    /// </summary>
    static Vector3[] ChainEdges(List<(Vector3 a, Vector3 b)> edges)
    {
        if (edges.Count < 3) return null;
        const float MATCH_SQ = 0.01f;

        var  used = new bool[edges.Count];
        var  loop = new List<Vector3> { edges[0].a };
        used[0]   = true;
        var  cur  = edges[0].b;

        for (int step = 0; step < edges.Count; step++)
        {
            bool found = false;
            for (int i = 0; i < edges.Count; i++)
            {
                if (used[i]) continue;
                if ((edges[i].a - cur).sqrMagnitude < MATCH_SQ)
                {
                    loop.Add(cur);
                    cur    = edges[i].b;
                    used[i] = true;
                    found  = true;
                    break;
                }
            }
            if (!found) break;
        }

        return loop.Count >= 3 ? loop.ToArray() : null;
    }

    // ── Selection ─────────────────────────────────────────────────────────────

    public void SetSelected(bool on)
    {
        if (on)
        {
            if (_selLine == null) BuildSelectionLine();
            _selLine?.gameObject.SetActive(true);
            // Dim the always-visible border so the yellow selection stands out
            if (_borderLine != null) _borderLine.widthMultiplier = 0.06f;
        }
        else
        {
            _selLine?.gameObject.SetActive(false);
            if (_borderLine != null) _borderLine.widthMultiplier = 0.10f;
        }
    }

    void BuildSelectionLine()
    {
        if (Outline == null) return;
        var go = new GameObject("SelLine");
        go.transform.SetParent(transform, false);
        _selLine = go.AddComponent<LineRenderer>();
        _selLine.useWorldSpace   = true;
        _selLine.loop            = true;
        _selLine.widthMultiplier = 0.18f;
        _selLine.sortingOrder    = 6;
        var mat = MakeMat(new Color(1f, 0.88f, 0f));
        mat.renderQueue = 3100;
        _selLine.sharedMaterial = mat;

        _selLine.positionCount = Outline.Length;
        for (int i = 0; i < Outline.Length; i++)
            _selLine.SetPosition(i, new Vector3(Outline[i].x, 0.12f, Outline[i].z));
    }

    // ── State ─────────────────────────────────────────────────────────────────

    public void SetOwned(bool owned)
    {
        IsOwned = owned;
        foreach (var m in Members) m.SetOwned(owned);

        if (owned && !HasCastle)
        {
            if (_tentGO == null) BuildTentVisual();
        }
        else if (!owned)
        {
            if (_tentGO != null) { Destroy(_tentGO); _tentGO = null; }
        }
    }

    public void SetCastle(bool hasCastle)
    {
        HasCastle = hasCastle;
        if (hasCastle)
        {
            // Castle territory: no beast, no tent (castle visual handles it)
            SetBeastDefeated();
            if (_tentGO != null) { Destroy(_tentGO); _tentGO = null; }
        }
        GetCenterMember()?.SetCastle(hasCastle);
    }

    /// <summary>Removes the beast from this territory (called after battle is won).</summary>
    public void SetBeastDefeated()
    {
        if (BeastTile != null) { BeastTile.SetBeast(false); BeastTile = null; }
        HasBeast = false;
    }

    public HexTile GetRepresentativeTile() => GetCenterMember();

    HexTile GetCenterMember()
    {
        if (Members == null || Members.Count == 0) return null;
        var c = Vector3.zero;
        foreach (var m in Members) c += m.transform.position;
        c /= Members.Count;
        HexTile best = null; float bestD = float.MaxValue;
        foreach (var m in Members)
        {
            float d = (m.transform.position - c).sqrMagnitude;
            if (d < bestD) { bestD = d; best = m; }
        }
        return best;
    }

    // ── Utility ───────────────────────────────────────────────────────────────

    // ── Tent visual (placed on conquered non-castle territories) ─────────────

    void BuildTentVisual()
    {
        var center = GetCenterMember();
        if (center == null) return;

        _tentGO = new GameObject("Tent");
        _tentGO.transform.SetParent(transform, false);
        _tentGO.transform.position = center.transform.position;

        var canvas = new Color(0.78f, 0.64f, 0.42f);  // tan cloth
        var roof   = new Color(0.55f, 0.14f, 0.14f);  // dark red roof
        var pole   = new Color(0.52f, 0.42f, 0.28f);  // wooden pole
        var flag   = new Color(0.90f, 0.16f, 0.16f);  // red flag
        var entry  = new Color(0.60f, 0.46f, 0.28f);  // door flap

        // Floor mat
        AddPrim(_tentGO, PrimitiveType.Cube,
            new Vector3(0f, 0.02f, 0f), new Vector3(0.58f, 0.03f, 0.58f),
            new Color(0.52f, 0.44f, 0.28f));
        // Tent body walls
        AddPrim(_tentGO, PrimitiveType.Cube,
            new Vector3(0f, 0.20f, 0f), new Vector3(0.50f, 0.30f, 0.48f), canvas);
        // Roof layer (wider, shorter)
        AddPrim(_tentGO, PrimitiveType.Cube,
            new Vector3(0f, 0.38f, 0f), new Vector3(0.56f, 0.15f, 0.54f), roof);
        // Centre pole
        AddPrim(_tentGO, PrimitiveType.Cylinder,
            new Vector3(0f, 0.52f, 0f), new Vector3(0.05f, 0.52f, 0.05f), pole);
        // Flag
        AddPrim(_tentGO, PrimitiveType.Cube,
            new Vector3(0.14f, 0.90f, 0f), new Vector3(0.22f, 0.11f, 0.04f), flag);
        // Door flap
        AddPrim(_tentGO, PrimitiveType.Cube,
            new Vector3(0f, 0.16f, 0.25f), new Vector3(0.22f, 0.25f, 0.04f), entry);
    }

    // ── Encircled border (unowned territory fully surrounded by owned ones) ──

    /// <summary>
    /// Shows or hides a red warning outline around this unowned territory when it
    /// is fully surrounded by owned (conquered) territories.
    /// </summary>
    public void SetEncircled(bool on)
    {
        if (on)
        {
            if (_encircledLine == null) BuildEncircledLine();
            if (_encircledLine != null) _encircledLine.gameObject.SetActive(true);
        }
        else
        {
            if (_encircledLine != null) _encircledLine.gameObject.SetActive(false);
        }
    }

    void BuildEncircledLine()
    {
        if (Outline == null || Outline.Length < 3) return;
        var go = new GameObject("EncircledLine");
        go.transform.SetParent(transform, false);
        _encircledLine = go.AddComponent<LineRenderer>();
        _encircledLine.useWorldSpace   = true;
        _encircledLine.loop            = true;
        _encircledLine.widthMultiplier = 0.18f;
        _encircledLine.sortingOrder    = 4;
        _encircledLine.sharedMaterial  = MakeMat(new Color(0.88f, 0.12f, 0.12f));

        _encircledLine.positionCount = Outline.Length;
        for (int i = 0; i < Outline.Length; i++)
            _encircledLine.SetPosition(i, new Vector3(Outline[i].x, 0.13f, Outline[i].z));
    }

    // ── Utility ───────────────────────────────────────────────────────────────

    static void AddPrim(GameObject parent, PrimitiveType t, Vector3 pos, Vector3 scale, Color col)
    {
        var go = GameObject.CreatePrimitive(t);
        go.transform.SetParent(parent.transform, false);
        go.transform.localPosition = pos;
        go.transform.localScale    = scale;
        Object.Destroy(go.GetComponent<Collider>());
        go.GetComponent<Renderer>().sharedMaterial = MakeMat(col);
    }

    static Material MakeMat(Color c)
    {
        var m = new Material(Shader.Find("Unlit/Color") ?? Shader.Find("Standard"));
        m.color = c; return m;
    }
}
