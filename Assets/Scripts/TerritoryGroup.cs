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
    private LineRenderer _highlightLine;   // feature 8 — light-blue accent RIM (hover/click)
    private GameObject   _highlightFillGO; // feature 8 — filled translucent region overlay
    private Material     _highlightFillMat;// per-instance fill material (alpha pulsed)
    private HighlightPulse _highlightPulse;// subtle breathing on the active group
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
        // AUDIT M6 — the graph-colour palette no longer tints faces; it drives the border
        // line only (so adjacent groups stay distinguishable).
        _baseColor = Palette[Mathf.Clamp(colorIndex, 0, Palette.Length - 1)];

        // AUDIT M3/M6 — biomes own the face colour. We no longer multiply a green ownership
        // tint into each hex (that broke batching AND corrupted the biome colour). Just notify
        // each hex it joined a group so it preserves its biome material, resizes its face to
        // full size and shows the grey separator hint.
        Color cliff = AverageBiomeColor(members);   // representative cliff colour (M3)
        foreach (var m in members)
        {
            m.HideSideExtrusion(); // group provides the cliff; per-hex sides are redundant
            m.OnJoinGroup(_baseColor);
        }

        Outline = ComputeOutline(members);
        if (Outline == null || Outline.Length < 3) return;

        BuildSides(Outline, cliff);          // AUDIT M3 — cliff = member biome colour, not green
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

        // R5 — garrison is now men-SIZED regiments (≤5 slots), scaled by territory size, keeping the
        // 1.3× hpMult (slightly tougher than the player's). ⟨calibrate base garrison men⟩.
        var rng3    = new System.Random(index * 3331);
        int tier    = Mathf.Clamp(members != null ? members.Count : 1, 1, 12);   // bigger region ⇒ bigger garrison
        int baseMen = 4 + tier + rng3.Next(0, 6);            // ⟨calibrate⟩ total garrison men
        int swMen   = Mathf.Max(1, Mathf.RoundToInt(baseMen * 0.6f));   // ~60% melee
        int arMen   = Mathf.Max(1, baseMen - swMen);                    // remainder ranged
        Garrison.Add(new UnitData(UnitData.UnitType.Swordsman, 1.3f, swMen));
        Garrison.Add(new UnitData(UnitData.UnitType.Archer,    1.3f, arMen));
    }

    // ── Visual builders ───────────────────────────────────────────────────────

    /// <summary>Representative biome colour for the cliff (audit M3) — averaged across members.</summary>
    static Color AverageBiomeColor(List<HexTile> members)
    {
        if (members == null || members.Count == 0) return new Color(0.50f, 0.55f, 0.40f);
        float r = 0f, g = 0f, b = 0f; int n = 0;
        foreach (var m in members)
        {
            var c = HexTileArt.BiomeColor(m.Biome);
            r += c.r; g += c.g; b += c.b; n++;
        }
        return n == 0 ? new Color(0.50f, 0.55f, 0.40f) : new Color(r / n, g / n, b / n);
    }

    // ── STEP B — per-vertex top heights so the merged cliff rides the members' raised tops ──

    /// <summary>Top Y at a perimeter vertex = max TopY of member tiles sharing that corner.</summary>
    float TopYAt(Vector3 v)
    {
        const float SQ = 0.01f;
        float best = float.MinValue;
        foreach (var m in Members)
        {
            if (m == null || m.WorldPoly == null) continue;
            foreach (var c in m.WorldPoly)
                if ((c - v).sqrMagnitude < SQ) { if (m.TopY > best) best = m.TopY; break; }
        }
        return best == float.MinValue ? RepresentativeTopY() : best;
    }

    /// <summary>Highest member top — fallback when a vertex can't be matched to a member.</summary>
    float RepresentativeTopY()
    {
        float mx = HexTile.FACE_BASELINE;
        if (Members != null) foreach (var m in Members) if (m != null && m.TopY > mx) mx = m.TopY;
        return mx;
    }

    /// <summary>The Y the merged cliff drops to: the lowest external-neighbour top, clamped
    /// below the lowest member top so every cliff quad has positive height.</summary>
    float GroupBottomY()
    {
        var memberSet = new HashSet<HexTile>(Members);
        float externalLow = float.MaxValue, minMember = float.MaxValue;
        foreach (var m in Members)
        {
            if (m == null) continue;
            if (m.TopY < minMember) minMember = m.TopY;
            if (m.Neighbors != null)
                foreach (var nb in m.Neighbors)
                    if (nb != null && !memberSet.Contains(nb) && nb.TopY < externalLow) externalLow = nb.TopY;
        }
        if (minMember == float.MaxValue) minMember = HexTile.FACE_BASELINE;
        float bottom = externalLow == float.MaxValue ? minMember - 0.25f : externalLow;
        return Mathf.Min(bottom, minMember - 0.1f);
    }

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

        float bottomY = GroupBottomY();
        int N = outline.Length;
        for (int i = 0; i < N; i++)
        {
            int j = (i + 1) % N;
            float topI = TopYAt(outline[i]), topJ = TopYAt(outline[j]);
            var A = new Vector3(outline[i].x, topI,    outline[i].z);
            var B = new Vector3(outline[j].x, topJ,    outline[j].z);
            var C = new Vector3(outline[j].x, bottomY, outline[j].z);
            var D = new Vector3(outline[i].x, bottomY, outline[i].z);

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
        _borderLine.widthMultiplier = HexTile.LARGE_LINE_WIDTH;   // same width as grey/red
        _borderLine.sortingOrder    = 3;
        // AUDIT M6 — the graph-colouring palette now tints THIS border line (it no longer
        // tints faces), so adjacent neutral groups stay distinguishable. Owned territories
        // hide it in favour of the red union outline + dashed inter-territory borders (SetOwned).
        var bm = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color"));
        bm.color = new Color(baseColor.r * 0.7f, baseColor.g * 0.7f, baseColor.b * 0.7f, 0.70f);
        bm.renderQueue = 3100;
        _borderLine.sharedMaterial = bm;

        _borderLine.positionCount = outline.Length;
        for (int i = 0; i < outline.Length; i++)   // STEP B — ride the members' raised tops
            _borderLine.SetPosition(i, new Vector3(outline[i].x, TopYAt(outline[i]) + 0.09f, outline[i].z));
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
            if (_borderLine != null) _borderLine.widthMultiplier = HexTile.LARGE_LINE_WIDTH;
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
        for (int i = 0; i < Outline.Length; i++)   // STEP B — ride the members' raised tops
            _selLine.SetPosition(i, new Vector3(Outline[i].x, TopYAt(Outline[i]) + 0.12f, Outline[i].z));
    }

    // ── Region highlight (feature 8 — filled overlay + accent rim + pulse) ──────

    /// <summary>"This is the region" highlight (research Approach A): a filled translucent BLUE
    /// overlay that rides per-tile elevation + a brighter perimeter accent rim + a subtle breathing
    /// pulse. Distinct from the yellow selection and the red/grey ownership borders. Driven by
    /// GameManager hover/click input. Both layers are built lazily once and toggled active.
    /// <paramref name="sticky"/> = a committed click (stronger fill/rim) vs a transient hover preview.</summary>
    public void SetHighlighted(bool on, bool sticky = false)
    {
        if (on)
        {
            if (_highlightFillGO == null) BuildHighlightFill();
            if (_highlightLine   == null) BuildHighlightLine();
            EnsurePulse(true);
            ApplyHighlightStrength(sticky);              // restyles hover↔sticky + sets pulse base
            if (_highlightFillGO != null) _highlightFillGO.SetActive(true);
            _highlightLine?.gameObject.SetActive(true);
        }
        else
        {
            EnsurePulse(false);
            if (_highlightFillGO != null) _highlightFillGO.SetActive(false);
            _highlightLine?.gameObject.SetActive(false);
        }
    }

    /// <summary>One combined fan-triangulated mesh covering every member tile's top face at
    /// TopY + 0.06 (world space). Fanning each tile's WorldPoly around its own centre naturally
    /// covers concave group shapes and rides per-tile elevation. Unlit, per-instance material.</summary>
    void BuildHighlightFill()
    {
        if (Members == null || Members.Count == 0) return;

        var verts = new List<Vector3>();
        var tris  = new List<int>();
        foreach (var m in Members)
        {
            if (m == null || m.WorldPoly == null || m.WorldPoly.Length < 3) continue;
            var poly = m.WorldPoly;
            int n    = poly.Length;
            float y  = m.TopY + 0.06f;     // above faces (TopY), below rim (+0.105) — no z-fight

            Vector3 c = Vector3.zero;
            for (int i = 0; i < n; i++) c += poly[i];
            c /= n;

            int centerIdx = verts.Count;
            verts.Add(new Vector3(c.x, y, c.z));
            int rimStart = verts.Count;
            for (int i = 0; i < n; i++) verts.Add(new Vector3(poly[i].x, y, poly[i].z));
            for (int i = 0; i < n; i++)    // fan: 6 triangles per hex
            {
                tris.Add(centerIdx);
                tris.Add(rimStart + i);
                tris.Add(rimStart + (i + 1) % n);
            }
        }
        if (verts.Count == 0) return;

        var go = new GameObject("HighlightFill");
        go.transform.SetParent(transform, false);
        var mesh = new Mesh();
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();          // unlit — no normals needed
        go.AddComponent<MeshFilter>().sharedMesh = mesh;

        _highlightFillMat = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color"));
        _highlightFillMat.renderQueue = 3100;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = _highlightFillMat;
        mr.sortingOrder   = 4;             // above borders/owner-rim (2-3), below rim(5)/yellow select(6)
        _highlightFillGO  = go;
    }

    void BuildHighlightLine()
    {
        if (Outline == null || Outline.Length < 3) return;
        var go = new GameObject("HighlightLine");
        go.transform.SetParent(transform, false);
        _highlightLine = go.AddComponent<LineRenderer>();
        _highlightLine.useWorldSpace   = true;
        _highlightLine.loop            = true;
        _highlightLine.widthMultiplier = 0.22f;             // brighter, beefier accent rim
        _highlightLine.sortingOrder    = 5;                 // above fill(4), below yellow selection (6)
        var mat = MakeMat(new Color(0.62f, 0.90f, 1f));     // bright light blue
        mat.renderQueue = 3100;
        _highlightLine.sharedMaterial = mat;

        _highlightLine.positionCount = Outline.Length;
        for (int i = 0; i < Outline.Length; i++)   // STEP B — ride the members' raised tops
            _highlightLine.SetPosition(i, new Vector3(Outline[i].x, TopYAt(Outline[i]) + 0.105f, Outline[i].z));
    }

    /// <summary>Hover (transient preview) vs sticky (committed click) styling. Sticky reads as a
    /// visible "commit": more opaque fill, wider + brighter rim. Also feeds the pulse its base values.</summary>
    void ApplyHighlightStrength(bool sticky)
    {
        Color fill     = sticky ? new Color(0.50f, 0.82f, 1.0f, 0.30f)
                                : new Color(0.47f, 0.81f, 1.0f, 0.18f);
        float rimWidth = sticky ? 0.24f : 0.20f;
        Color rimCol   = sticky ? new Color(0.74f, 0.94f, 1f)     // slightly brighter on commit
                                : new Color(0.62f, 0.90f, 1f);

        if (_highlightFillMat != null) _highlightFillMat.color = fill;
        if (_highlightLine != null)
        {
            _highlightLine.widthMultiplier  = rimWidth;
            _highlightLine.sharedMaterial.color = rimCol;
        }
        if (_highlightPulse != null) _highlightPulse.SetBase(fill.a, rimWidth);
    }

    /// <summary>Toggles the one-sin breathing component on the fill GO (cheap: one group at a time).</summary>
    void EnsurePulse(bool on)
    {
        if (on)
        {
            if (_highlightPulse == null && _highlightFillGO != null)
                _highlightPulse = _highlightFillGO.AddComponent<HighlightPulse>();
            if (_highlightPulse != null)
            {
                _highlightPulse.FillMat = _highlightFillMat;
                _highlightPulse.Rim     = _highlightLine;
                _highlightPulse.enabled = true;
            }
        }
        else if (_highlightPulse != null)
        {
            _highlightPulse.enabled = false;
        }
    }

    // ── State ─────────────────────────────────────────────────────────────────

    /// <summary>Owner accent for the faint inner rim on owned tiles (audit M6).</summary>
    static readonly Color OwnerAccent = new Color(1f, 0.86f, 0.32f);

    public void SetOwned(bool owned)
    {
        IsOwned = owned;
        foreach (var m in Members) { m.SetOwnerColor(OwnerAccent); m.SetOwned(owned); }

        // Owned territories drop their black outline; HexGrid draws the red union outline
        // and dashed borders between adjacent owned territories instead.
        if (_borderLine != null) _borderLine.gameObject.SetActive(!owned);

        // No outpost/tent marker — conquered land is simply occupied (the red border
        // + grey separators show ownership).
        if (!owned && _tentGO != null) { Destroy(_tentGO); _tentGO = null; }
    }

    /// <summary>
    /// Marks this group as the capital territory. <paramref name="target"/> lets the caller
    /// pin the castle to a SPECIFIC member (the founded tile) instead of the group centroid —
    /// without it, founding on a non-centroid hex would build a SECOND capital on the centroid.
    /// </summary>
    public void SetCastle(bool hasCastle, HexTile target = null)
    {
        HasCastle = hasCastle;
        if (hasCastle)
        {
            // Castle territory: no beast, no tent (castle visual handles it)
            SetBeastDefeated();
            if (_tentGO != null) { Destroy(_tentGO); _tentGO = null; }
        }
        (target ?? GetCenterMember())?.SetCastle(hasCastle);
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
        for (int i = 0; i < Outline.Length; i++)   // STEP B — ride the members' raised tops
            _encircledLine.SetPosition(i, new Vector3(Outline[i].x, TopYAt(Outline[i]) + 0.13f, Outline[i].z));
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

/// <summary>Subtle "breathing" pulse for the active region highlight — one sin per active group.
/// Lerps the fill alpha ±0.06 and bumps the rim widthMultiplier +0.04. Uses unscaledTime so the
/// highlight keeps breathing even while the game is paused on a selection.</summary>
public class HighlightPulse : MonoBehaviour
{
    public Material     FillMat;   // per-instance fill material (alpha animated)
    public LineRenderer Rim;       // accent rim (width animated)

    float _baseAlpha = 0.18f;      // set from ApplyHighlightStrength (hover vs sticky)
    float _baseRim   = 0.20f;

    /// <summary>Re-seeds the pulse around the current hover/sticky base values.</summary>
    public void SetBase(float alpha, float rim) { _baseAlpha = alpha; _baseRim = rim; }

    void Update()
    {
        float p = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 4f);   // 0..1
        if (FillMat != null)
        {
            var c = FillMat.color;
            c.a   = _baseAlpha + (p - 0.5f) * 0.12f;   // ±0.06 around base alpha
            FillMat.color = c;
        }
        if (Rim != null) Rim.widthMultiplier = _baseRim + p * 0.04f;
    }
}
