using UnityEngine;
using System.Collections.Generic;

// ═══════════════════════════════════════════════════════════════════════════════
//  MAP DESIGN SPECIFICATION
// ═══════════════════════════════════════════════════════════════════════════════
//
//  GRID: pointy-top regular hexagons, odd-row right-offset.
//        Default 50 cols × 50 rows, radius 2.5 wu ≈ 216 × 188 world units.
//
//  TERRAIN TYPES
//  ─────────────
//  Land    — playable, claimable, has resources.  92%-scaled hex face at Y=+0.05.
//  Ocean   — impassable surrounding water.  Full hex face at Y=-0.02.
//            NW→SE depth gradient (darker far, lighter near) in isometric view.
//  Lake    — impassable interior water body.  92%-scaled face at Y=+0.02.
//            3–4 lakes placed; one large strategic lake (10-15 hexes) near centre;
//            others 5–8 hexes each.  Total lake coverage ≤ 5% of land hexes.
//            Placed only in the deep interior (≥3 hops from ocean).
//  River   — impassable narrow channel. 94%-scaled face.
//            (Reserved for future manual placement; not auto-generated here.)
//
//  TERRITORIES
//  ───────────
//  Land hexes are grouped into TerritoryGroup units of 4–9 hexes.
//  Size distribution: 20% small (4–5), 60% medium (6–7), 20% large (8–9).
//  No two large groups may be adjacent.
//  Graph colouring ensures adjacent groups never share the same terrain colour.
//  Individual hexes stay visible and clickable for per-hex resource interaction.
//  TerritoryGroup provides the merged cliff extrusion and perimeter border.
//
//  STRATEGIC WATER RULES
//  ─────────────────────
//  • Lakes are interior-only (away from coast) so they create chokepoints.
//  • The large central lake forces armies to route around it.
//  • After all water placement, a connectivity BFS guarantees every land hex
//    remains reachable from every other land hex.
//
// ═══════════════════════════════════════════════════════════════════════════════

[DefaultExecutionOrder(-60)]
public class HexGrid : MonoBehaviour
{
    // ── Inspector parameters ─────────────────────────────────────────────────
    [SerializeField] private float _hexRadius = 2.5f;   // centre → corner, world units
    [SerializeField] private int   _gridCols  = 50;
    [SerializeField] private int   _gridRows  = 50;
    [SerializeField] private int   _seed      = 137;

    // ── Runtime ───────────────────────────────────────────────────────────────
    private float _mapWidth;   // computed in Awake
    private float _mapHeight;

    private HexTile[]        _territories;
    private TerritoryGroup[] _groups;
    private Dictionary<(int,int), HexTile> _hexMap;

    private GameObject _borderContainer;
    private Material   _borderMat;

    // ── Awake: full map generation pipeline ───────────────────────────────────

    void Awake()
    {
        _seed = UnityEngine.Random.Range(1, 99999); // random world each load

        float dX     = _hexRadius * Mathf.Sqrt(3f); // horizontal centre-to-centre
        float dZ     = _hexRadius * 1.5f;            // vertical centre-to-centre
        _mapWidth    = _gridCols * dX;
        _mapHeight   = _gridRows * dZ;

        float offsetX = (_gridCols - 1) * dX * 0.5f;
        float offsetZ = (_gridRows - 1) * dZ * 0.5f;

        _hexMap      = new Dictionary<(int, int), HexTile>();
        var tileList = new List<HexTile>(_gridCols * _gridRows);

        // ── 1. Create hex GameObjects ─────────────────────────────────────────
        for (int row = 0; row < _gridRows; row++)
        for (int col = 0; col < _gridCols; col++)
        {
            float x = col * dX + (row % 2 == 1 ? dX * 0.5f : 0f) - offsetX;
            float z = row * dZ - offsetZ;

            var go = new GameObject($"Hex_{col}_{row}");
            go.transform.SetParent(transform, false);
            go.transform.position = new Vector3(x, 0f, z);

            go.AddComponent<MeshFilter>();
            go.AddComponent<MeshRenderer>();
            go.AddComponent<MeshCollider>();

            var tile = go.AddComponent<HexTile>();
            tile.InitHex(tileList.Count, col, row, _hexRadius, _mapWidth, _mapHeight);
            _hexMap[(col, row)] = tile;
            tileList.Add(tile);
        }
        _territories = tileList.ToArray();

        // ── 2. Wire hex neighbours ────────────────────────────────────────────
        for (int row = 0; row < _gridRows; row++)
        for (int col = 0; col < _gridCols; col++)
        {
            var nbList = new List<HexTile>(6);
            foreach (var (nc, nr) in HexNeighbourCoords(col, row))
                if (_hexMap.TryGetValue((nc, nr), out var nb))
                    nbList.Add(nb);
            _hexMap[(col, row)].SetNeighbors(nbList);
        }

        // ── 3. Classify terrain ───────────────────────────────────────────────
        ClassifyTerrain();
        PlaceInteriorLakes();
        EnsureConnectivity();
        FormLakeBodies();

        // ── 4. Ocean depth gradient ───────────────────────────────────────────
        ApplyOceanGradient();

        // ── 5. Distribute resources ───────────────────────────────────────────
        AssignResources();

        // ── 6. Form territory groups ──────────────────────────────────────────
        FormTerritoryGroups();
    }

    // ── Terrain classification ────────────────────────────────────────────────

    void ClassifyTerrain()
    {
        foreach (var tile in _territories)
        {
            bool land = IsContinent(tile.MapSite, _mapWidth, _mapHeight, _seed);
            tile.SetType(land ? TerritoryType.Land : TerritoryType.Ocean);
        }

        // Force a patch of land at the exact map centre (guarantees a castle site)
        var centre = GetAbsoluteCentreTile();
        centre.SetType(TerritoryType.Land);
        foreach (var nb in centre.Neighbors)
            nb.SetType(TerritoryType.Land);
    }

    // ── Interior lake placement ────────────────────────────────────────────────

    /// <summary>
    /// Places 3–4 irregular lake patches entirely inside the continent.
    /// One large strategic lake (10–15 hexes) is forced near the map centre.
    /// All other lakes are 5–8 hexes.  Total lake hex count is capped at
    /// max(15, 5% of land hexes) to prevent the map from being overwhelmed.
    /// </summary>
    void PlaceInteriorLakes()
    {
        var rng = new System.Random(_seed + 1337);

        // Count land hexes to set a hard cap
        int landCount = 0;
        foreach (var t in _territories) if (t.Type == TerritoryType.Land) landCount++;
        int maxLakeHexes = Mathf.Max(15, landCount / 20); // at most 5% of land

        int placed = 0; // total lake hexes placed so far

        // ── 1. Strategic central lake ─────────────────────────────────────────
        // Collect deep-interior tiles within ~15% of map centre
        float centreRadius2 = (_mapWidth * 0.15f) * (_mapWidth * 0.15f);
        var   centreDeep    = new List<HexTile>();
        foreach (var t in _territories)
            if (t.Type == TerritoryType.Land && t.transform.position.sqrMagnitude < centreRadius2)
                if (MinHopsToWater(t) >= 3)
                    centreDeep.Add(t);

        if (centreDeep.Count > 0)
        {
            var seed = centreDeep[rng.Next(centreDeep.Count)];
            int target = 10 + rng.Next(6); // 10–15 hexes
            target = Mathf.Min(target, maxLakeHexes - placed);
            if (target >= 5)
                placed += GrowLake(seed, target, rng);
        }

        // ── 2. Smaller scattered lakes ────────────────────────────────────────
        int extraLakes = 2 + rng.Next(2); // 2–3 more
        var deepInterior = new List<HexTile>();
        foreach (var t in _territories)
            if (t.Type == TerritoryType.Land && MinHopsToWater(t) >= 3)
                deepInterior.Add(t);
        Shuffle(deepInterior, rng);

        foreach (var seed in deepInterior)
        {
            if (extraLakes <= 0) break;
            if (placed >= maxLakeHexes) break;
            if (seed.Type != TerritoryType.Land) continue;

            int target = 5 + rng.Next(4); // 5–8 hexes
            target = Mathf.Min(target, maxLakeHexes - placed);
            if (target < 3) break;

            placed += GrowLake(seed, target, rng);
            extraLakes--;
        }
    }

    /// <summary>
    /// BFS-floods from seed up to <paramref name="target"/> land hexes, marking them Lake.
    /// Only expands to tiles at least 2 hops from ocean.
    /// Returns the number of hexes actually converted.
    /// </summary>
    int GrowLake(HexTile seed, int target, System.Random rng)
    {
        var added    = new HashSet<HexTile>();
        var frontier = new Queue<HexTile>();

        seed.SetType(TerritoryType.Lake);
        added.Add(seed);
        frontier.Enqueue(seed);

        while (added.Count < target && frontier.Count > 0)
        {
            var cur  = frontier.Dequeue();
            var nbs  = new List<HexTile>(cur.Neighbors);
            Shuffle(nbs, rng);
            foreach (var nb in nbs)
            {
                if (added.Count >= target) break;
                if (added.Contains(nb)) continue;
                if (nb.Type != TerritoryType.Land) continue;
                if (MinHopsToWater(nb) < 2) continue; // keep away from coast
                nb.SetType(TerritoryType.Lake);
                added.Add(nb);
                frontier.Enqueue(nb);
            }
        }
        return added.Count;
    }

    /// <summary>
    /// Returns the minimum number of hops to any Ocean tile (capped at 4 for speed).
    /// </summary>
    int MinHopsToWater(HexTile start)
    {
        if (start.Type == TerritoryType.Ocean) return 0;
        var visited = new HashSet<HexTile> { start };
        var queue   = new Queue<(HexTile tile, int depth)>();
        queue.Enqueue((start, 0));
        while (queue.Count > 0)
        {
            var (cur, d) = queue.Dequeue();
            if (d >= 4) continue; // cap search depth
            foreach (var nb in cur.Neighbors)
            {
                if (nb.Type == TerritoryType.Ocean) return d + 1;
                if (visited.Contains(nb)) continue;
                visited.Add(nb);
                queue.Enqueue((nb, d + 1));
            }
        }
        return 4;
    }

    // ── Connectivity guarantee ────────────────────────────────────────────────

    /// <summary>
    /// BFS from any passable hex; if any other land hex is unreachable, converts
    /// a blocking Lake neighbour to Land to restore connectivity.
    /// </summary>
    void EnsureConnectivity()
    {
        var landHexes = new List<HexTile>();
        foreach (var t in _territories)
            if (t.IsPassable) landHexes.Add(t);
        if (landHexes.Count == 0) return;

        var reachable = new HashSet<HexTile>();
        var queue     = new Queue<HexTile>();
        reachable.Add(landHexes[0]);
        queue.Enqueue(landHexes[0]);
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            foreach (var nb in cur.Neighbors)
            {
                if (!reachable.Contains(nb) && nb.IsPassable)
                {
                    reachable.Add(nb);
                    queue.Enqueue(nb);
                }
            }
        }

        // Restore any isolated land hex by converting one blocking Lake neighbour to Land
        foreach (var t in landHexes)
        {
            if (reachable.Contains(t)) continue;
            foreach (var nb in t.Neighbors)
            {
                if (nb.Type == TerritoryType.Lake || nb.Type == TerritoryType.River)
                {
                    nb.SetType(TerritoryType.Land);
                    break;
                }
            }
        }
    }

    // ── Isometric ocean depth gradient ────────────────────────────────────────

    void ApplyOceanGradient()
    {
        float minD = float.MaxValue, maxD = float.MinValue;
        foreach (var t in _territories)
        {
            float d = t.transform.position.x + t.transform.position.z;
            if (d < minD) minD = d;
            if (d > maxD) maxD = d;
        }
        float range = Mathf.Max(maxD - minD, 0.001f);
        foreach (var t in _territories)
        {
            if (t.Type != TerritoryType.Ocean) continue;
            float frac = (t.transform.position.x + t.transform.position.z - minD) / range;
            t.ApplyOceanDepth(frac);
        }
    }

    // ── Resource distribution ─────────────────────────────────────────────────

    void AssignResources()
    {
        var rng      = new System.Random(_seed + 99);
        int centreIdx = GetAbsoluteCentreTile()?.Index ?? -1;
        var cands    = new List<HexTile>();
        foreach (var t in _territories)
            if (t.Type == TerritoryType.Land && t.Index != centreIdx)
                cands.Add(t);
        Shuffle(cands, rng);

        int   count = Mathf.RoundToInt(cands.Count * (0.22f + (float)rng.NextDouble() * 0.10f));
        var   types = new[] { ResourceType.Wheat, ResourceType.Tree, ResourceType.Rock };
        for (int i = 0; i < Mathf.Min(count, cands.Count); i++)
            cands[i].SetResource(types[rng.Next(types.Length)], rng.Next(3, 12));
    }

    // ── Lake body formation ───────────────────────────────────────────────────

    /// <summary>
    /// Flood-fills connected Lake tiles into LakeBody groups.
    /// Each body gets its own LakeBody MonoBehaviour which handles the unified
    /// seamless visual and click-selection.
    /// </summary>
    void FormLakeBodies()
    {
        var visited = new HashSet<HexTile>();
        int idx     = 0;

        foreach (var tile in _territories)
        {
            if (tile.Type != TerritoryType.Lake || visited.Contains(tile)) continue;

            var group    = new List<HexTile>();
            var queue    = new Queue<HexTile>();
            queue.Enqueue(tile);
            visited.Add(tile);

            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                group.Add(cur);
                foreach (var nb in cur.Neighbors)
                {
                    if (nb.Type == TerritoryType.Lake && !visited.Contains(nb))
                    { visited.Add(nb); queue.Enqueue(nb); }
                }
            }

            var go = new GameObject($"Lake_{idx}");
            go.transform.SetParent(transform, false);
            var lb = go.AddComponent<LakeBody>();
            lb.Init(idx, group);
            foreach (var m in group) m.SetLakeBody(lb);
            idx++;
        }
    }

    // ── Territory group formation ─────────────────────────────────────────────

    /// <summary>
    /// Groups land hexes into TerritoryGroup blobs (4–9 hexes each).
    /// Size distribution: 20 % small / 60 % medium / 20 % large.
    /// Large groups may not be adjacent to each other.
    /// A graph-colouring pass ensures adjacent groups never share the same colour.
    /// </summary>
    void FormTerritoryGroups()
    {
        var rng       = new System.Random(_seed + 7654);
        var landTiles = new List<HexTile>();
        foreach (var t in _territories)
            if (t.Type == TerritoryType.Land) landTiles.Add(t);
        Shuffle(landTiles, rng);

        var assigned  = new HashSet<HexTile>();
        var rawGroups = new List<List<HexTile>>();

        foreach (var seed in landTiles)
        {
            if (assigned.Contains(seed)) continue;

            // Choose target size
            int roll = rng.Next(100);
            int target =
                roll < 20 ? 4 + rng.Next(2) :   // small  4–5
                roll < 80 ? 6 + rng.Next(2) :   // medium 6–7
                            8 + rng.Next(2);     // large  8–9

            // Demote large → medium if adjacent to an existing large group
            if (target >= 8)
            {
                foreach (var nb in seed.Neighbors)
                    if (nb.GroupIndex >= 0 && rawGroups[nb.GroupIndex].Count >= 8)
                    { target = 6 + rng.Next(2); break; }
            }

            var group = new List<HexTile> { seed };
            assigned.Add(seed);

            // BFS growth: prefer candidates with more group-member neighbours
            while (group.Count < target)
            {
                var cands = new List<HexTile>();
                foreach (var m in group)
                    foreach (var nb in m.Neighbors)
                        if (!assigned.Contains(nb) && nb.Type == TerritoryType.Land
                            && !cands.Contains(nb))
                            cands.Add(nb);
                if (cands.Count == 0) break;

                cands.Sort((a, b) =>
                {
                    int sa = 0, sb = 0;
                    foreach (var nb in a.Neighbors) if (group.Contains(nb)) sa++;
                    foreach (var nb in b.Neighbors) if (group.Contains(nb)) sb++;
                    return sb.CompareTo(sa);
                });

                var chosen = cands[rng.Next(Mathf.Min(3, cands.Count))];
                group.Add(chosen);
                assigned.Add(chosen);
            }

            if (group.Count >= 3)
            {
                int gi = rawGroups.Count;
                foreach (var m in group) m.SetGroupIndex(gi);
                rawGroups.Add(group);
            }
        }

        // Absorb any straggler land hexes into a neighbouring group
        foreach (var tile in landTiles)
        {
            if (tile.GroupIndex >= 0) continue;
            foreach (var nb in tile.Neighbors)
            {
                if (nb.GroupIndex >= 0)
                {
                    tile.SetGroupIndex(nb.GroupIndex);
                    rawGroups[nb.GroupIndex].Add(tile);
                    break;
                }
            }
        }

        // ── Graph colouring ───────────────────────────────────────────────────
        int G = rawGroups.Count;
        var adjSets = new HashSet<int>[G];
        for (int i = 0; i < G; i++) adjSets[i] = new HashSet<int>();
        foreach (var tile in _territories)
        {
            if (tile.GroupIndex < 0) continue;
            foreach (var nb in tile.Neighbors)
                if (nb.GroupIndex >= 0 && nb.GroupIndex != tile.GroupIndex)
                    adjSets[tile.GroupIndex].Add(nb.GroupIndex);
        }

        var colorIdx = new int[G];
        for (int i = 0; i < G; i++) colorIdx[i] = -1;
        int P = TerritoryGroup.Palette.Length;
        for (int i = 0; i < G; i++)
        {
            var used = new HashSet<int>();
            foreach (int j in adjSets[i]) if (colorIdx[j] >= 0) used.Add(colorIdx[j]);
            for (int c = 0; c < P; c++) if (!used.Contains(c)) { colorIdx[i] = c; break; }
            if (colorIdx[i] < 0) colorIdx[i] = 0;
        }

        // ── Create TerritoryGroup GameObjects ─────────────────────────────────
        _groups = new TerritoryGroup[G];
        for (int i = 0; i < G; i++)
        {
            var go = new GameObject($"Group_{i}");
            go.transform.SetParent(transform, false);
            var tg = go.AddComponent<TerritoryGroup>();
            tg.Init(i, rawGroups[i], colorIdx[i]);
            foreach (var m in rawGroups[i]) m.SetGroup(tg);
            _groups[i] = tg;
        }
    }

    // ── Ownership border ──────────────────────────────────────────────────────

    /// <summary>
    /// Draws a thick red outline around every connected cluster of owned tiles.
    /// Uses TerritoryGroup.ComputeOutline per connected component so the whole
    /// island of ownership is enclosed in one clean polygon instead of individual
    /// edge segments.
    /// </summary>
    public void RefreshOwnershipBorder()
    {
        if (_borderContainer != null) Destroy(_borderContainer);
        _borderContainer = new GameObject("OwnershipBorder");
        _borderContainer.transform.SetParent(transform, false);

        if (_borderMat == null)
        {
            _borderMat       = new Material(Shader.Find("Unlit/Color") ?? Shader.Find("Standard"));
            _borderMat.color = new Color(0.90f, 0.12f, 0.12f);
        }

        // Collect all owned tiles
        var ownedSet  = new HashSet<HexTile>();
        var ownedList = new List<HexTile>();
        foreach (var t in _territories)
            if (t.IsOwned) { ownedSet.Add(t); ownedList.Add(t); }
        if (ownedList.Count == 0) return;

        // BFS to find connected components of owned tiles
        var visited = new HashSet<HexTile>();
        foreach (var seed in ownedList)
        {
            if (visited.Contains(seed)) continue;

            var component = new List<HexTile>();
            var queue     = new Queue<HexTile>();
            queue.Enqueue(seed);
            visited.Add(seed);
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                component.Add(cur);
                foreach (var nb in cur.Neighbors)
                    if (ownedSet.Contains(nb) && !visited.Contains(nb))
                    { visited.Add(nb); queue.Enqueue(nb); }
            }

            // Build outline for this connected component and draw one LineRenderer
            var outline = TerritoryGroup.ComputeOutline(component);
            if (outline == null || outline.Length < 3) continue;

            var go = new GameObject("OwnedBorder");
            go.transform.SetParent(_borderContainer.transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace   = true;
            lr.loop            = true;
            lr.widthMultiplier = 0.30f;
            lr.sortingOrder    = 5;
            lr.sharedMaterial  = _borderMat;
            lr.positionCount   = outline.Length;
            for (int i = 0; i < outline.Length; i++)
                lr.SetPosition(i, new Vector3(outline[i].x, 0.18f, outline[i].z));
        }

        // After redrawing ownership, update which unowned groups are encircled
        RefreshEncircledBorders();
    }

    /// <summary>
    /// For each unowned TerritoryGroup, checks whether every adjacent territory
    /// group is owned.  If so the group is "encircled" and gets a red outline so
    /// the player can see the gap in their kingdom.
    /// </summary>
    void RefreshEncircledBorders()
    {
        if (_groups == null) return;
        foreach (var group in _groups)
        {
            if (group == null) continue;

            // Owned groups are never encircled
            if (group.IsOwned) { group.SetEncircled(false); continue; }

            // Collect all adjacent TerritoryGroups (neighbour tiles belonging to a different group)
            var adjGroups = new HashSet<TerritoryGroup>();
            foreach (var tile in group.Members)
                foreach (var nb in tile.Neighbors)
                    if (nb.Group != null && nb.Group != group)
                        adjGroups.Add(nb.Group);

            // Encircled = has at least one neighbour group AND all of them are owned
            bool encircled = adjGroups.Count > 0;
            foreach (var adj in adjGroups)
                if (!adj.IsOwned) { encircled = false; break; }

            group.SetEncircled(encircled);
        }
    }

    // ── Public API ────────────────────────────────────────────────────────────

    public HexTile GetCenterTile()
    {
        HexTile best = null; float bestD = float.MaxValue;
        foreach (var t in _territories)
        {
            if (t.Type != TerritoryType.Land) continue;
            float d = t.transform.position.sqrMagnitude;
            if (d < bestD) { bestD = d; best = t; }
        }
        return best ?? GetAbsoluteCentreTile();
    }

    public TerritoryGroup GetCenterGroup() => GetCenterTile()?.Group;

    HexTile GetAbsoluteCentreTile()
    {
        HexTile best = null; float bestD = float.MaxValue;
        foreach (var t in _territories)
        {
            float d = t.transform.position.sqrMagnitude;
            if (d < bestD) { bestD = d; best = t; }
        }
        return best;
    }

    public List<HexTile>            GetNeighbors(HexTile t)  => t.Neighbors;
    public IEnumerable<HexTile>     AllTiles()                => _territories;
    public IEnumerable<TerritoryGroup> AllGroups()            => _groups;
    public void ClearHighlights() { }

    // ── Hex geometry helpers ──────────────────────────────────────────────────

    /// <summary>
    /// Returns the 6 (col, row) neighbour coordinates for a pointy-top hex
    /// with odd-row right offset.
    /// </summary>
    public static (int col, int row)[] HexNeighbourCoords(int col, int row)
    {
        if (row % 2 == 0)
            return new (int, int)[]
            {
                (col+1, row),  (col-1, row),
                (col,   row-1),(col-1, row-1),
                (col,   row+1),(col-1, row+1)
            };
        else
            return new (int, int)[]
            {
                (col+1, row),  (col-1, row),
                (col+1, row-1),(col,   row-1),
                (col+1, row+1),(col,   row+1)
            };
    }

    // ── Continent shape ───────────────────────────────────────────────────────

    static bool IsContinent(Vector2 site, float w, float h, int seed)
    {
        float nx = site.x / w - 0.5f;
        float ny = site.y / h - 0.5f;

        // Two independent noise offsets derived from the seed
        int   s1  = seed % 997;
        int   s2  = (seed / 7 + 31) % 997;
        float ox1 = s1 * 0.137f +  5f, oy1 = s1 * 0.113f + 10f;
        float ox2 = s2 * 0.151f + 20f, oy2 = s2 * 0.127f + 35f;

        // ── Domain warp ────────────────────────────────────────────────────────
        // Displace the evaluation point by low-frequency Perlin noise before
        // computing distance-from-centre.  This turns the fixed ellipse into an
        // irregular organic blob with bays and peninsulas.
        const float WARP = 0.38f;
        float wx = (Mathf.PerlinNoise(ox1 + nx * 1.7f, oy1 + ny * 1.7f) - 0.5f) * WARP;
        float wy = (Mathf.PerlinNoise(ox2 + nx * 1.7f, oy2 + ny * 1.7f) - 0.5f) * WARP;

        float wnx = nx + wx;
        float wny = ny + wy;

        // ── Seed-dependent rotation + aspect ratio ─────────────────────────────
        // Gives each world a different orientation and elongation.
        float angle  = (seed % 180) * Mathf.Deg2Rad;         // 0–180° rotation
        float aspect = 0.65f + (seed % 73) / 73f * 0.80f;   // 0.65–1.45 stretch

        float rx =  wnx * Mathf.Cos(angle) + wny * Mathf.Sin(angle);
        float ry = -wnx * Mathf.Sin(angle) + wny * Mathf.Cos(angle);
        rx *= aspect;   // elongate / squash one axis

        float dist = Mathf.Sqrt(rx * rx + ry * ry);

        // ── Threshold ──────────────────────────────────────────────────────────
        // Slight per-seed size variation so some worlds feel bigger or smaller.
        float inner = 0.22f + (seed % 41) / 410f;   // 0.22–0.32
        float outer = 0.40f + (seed % 41) / 410f;   // 0.40–0.50
        float thr   = Mathf.InverseLerp(inner, outer, dist);

        return ContourNoise(site, w, h, seed) > thr;
    }

    static float ContourNoise(Vector2 site, float w, float h, int seed)
    {
        float px = site.x / w, py = site.y / h;
        float ox = (seed % 997) * 0.137f + 20f, oy = (seed % 997) * 0.113f + 40f;
        // 5 octaves with faster falloff so low-frequency shapes dominate but
        // medium-frequency bumps still create peninsulas and bays.
        float noise = 0f, amp = 1f, freq = 1.2f, total = 0f;
        for (int oct = 0; oct < 5; oct++)
        {
            noise += Mathf.PerlinNoise(ox + px * freq, oy + py * freq) * amp;
            total += amp; freq *= 2.3f; amp *= 0.45f;
        }
        return noise / total;
    }

    // ── Utility ───────────────────────────────────────────────────────────────

    static void Shuffle<T>(List<T> list, System.Random rng)
    {
        for (int i = list.Count - 1; i > 0; i--)
        { int j = rng.Next(i+1); var tmp = list[i]; list[i] = list[j]; list[j] = tmp; }
    }
}
