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
    private Material   _dashMat;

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

        // ── 3. Phase-2 terrain generation pipeline (P2_DESIGN_terrain, CORRECTED order) ─
        ClassifyBiomes();             // Land/Ocean + noise + biome (base texture)
        PlaceInteriorLakes();         // interior lakes (need biomes for oasis adjacency next)
        AssignOasis();                // Desert→Oasis (after lakes exist — audit M1)
        GenerateMountains();          // ridge-walk mountains (overwrite Hills→Mountain)
        EnsureMountainConnectivity(); // open lowest walls so foothills stay reachable (guarded — B2)
        EnsureConnectivity();         // water connectivity (converts blocking lakes to land)
        FormLakeBodies();             // unify lake visuals
        ApplyOceanGradient();         // ocean depth gradient
        ClassifyShores();             // shore types on ocean tiles adjacent to land
        ApplyTransitions();           // FINAL neighbour-aware edge blend (after mtns+shores — M4)
        // R0: resource-tile income system removed — AssignBiomeResources() no longer called,
        // so every tile's Resource stays Empty. Biome data is untouched; extractors (R3) will
        // replace passive resource tiles. The method body is retained (dead) for reference.
        FormTerritoryGroups();        // group land + passable foothills, exclude walls (B1)
    }

    // ── Biome classification (replaces ClassifyTerrain) ─────────────────────────

    /// <summary>
    /// Sets Land/Ocean (continent noise), forces the centre land patch, then for every
    /// land tile computes elevation/moisture/temperature (Fractal + latitude), stores them
    /// via SetNoise, and classifies a base biome via the decision tree (SetBiome).
    /// Transitions are deferred to ApplyTransitions() (final pass), so the neighbour-biome
    /// list passed here is just the current snapshot.
    /// </summary>
    void ClassifyBiomes()
    {
        // Land / Ocean
        foreach (var tile in _territories)
        {
            bool land = IsContinent(tile.MapSite, _mapWidth, _mapHeight, _seed);
            tile.SetType(land ? TerritoryType.Land : TerritoryType.Ocean);
        }

        // Force a patch of land at the exact map centre (guarantees a castle site, mtn-free)
        var centre = GetAbsoluteCentreTile();
        centre.SetType(TerritoryType.Land);
        foreach (var nb in centre.Neighbors)
            nb.SetType(TerritoryType.Land);

        // ── B1 RANK-NORMALIZATION ─────────────────────────────────────────────
        // Raw normalized Perlin-fBm (Fractal) clusters around ~0.5 (realized max only
        // ~0.70-0.75), so absolute thresholds like elev>=0.80 NEVER fire. Instead we
        // gather every land tile's raw elevation + moisture, map each to [0,1] by sorted
        // RANK (idx/(n-1)) so the fields become perfectly uniform, then classify from the
        // rank-normalized eN/mN. Deterministic (stable index tiebreak), O(n log n).
        var landTiles = new List<HexTile>();
        foreach (var tile in _territories)
            if (tile.Type == TerritoryType.Land) landTiles.Add(tile);

        int  n        = landTiles.Count;
        var  rawElev  = new float[n];
        var  rawMoist = new float[n];
        for (int i = 0; i < n; i++)
        {
            var site    = landTiles[i].MapSite;
            rawElev[i]  = Fractal(site, _mapWidth, _mapHeight, _seed, 500, 5, 1.6f, 2.2f, 0.50f);
            rawMoist[i] = Fractal(site, _mapWidth, _mapHeight, _seed, 900, 4, 2.0f, 2.0f, 0.55f);
        }
        var elevN  = RankNormalize(rawElev);   // [0,1] by rank — uniform field
        var moistN = RankNormalize(rawMoist);

        // Noise + biome per land tile. SetNoise FIRST (stores normalized Elevation),
        // SetBiome consumes it. Thresholds below assume the rank-uniform [0,1] field.
        for (int i = 0; i < n; i++)
        {
            var   tile = landTiles[i];
            float eN   = elevN[i];
            float mN   = moistN[i];
            // Temperature stays latitude-driven; boost the latitude term to (1 - lat*1.25)
            // so the cold band reaches Tundra range even on compact continents.
            float lat  = Mathf.Abs(tile.MapSite.y / _mapHeight - 0.5f) * 2f;
            float temp = Mathf.Clamp01((1f - lat * 1.25f) - 0.30f * eN + 0.10f * (mN - 0.5f));
            tile.SetNoise(eN, mN, temp);

            BiomeType b;
            if      (eN >= 0.80f)                                    b = BiomeType.Hills;  // top 20% elevation
            else if (temp <= 0.25f)                                  b = BiomeType.Tundra;
            else if (temp >= 0.55f && mN < 0.35f)                    b = BiomeType.Desert;
            else if (mN >= 0.50f && temp >= 0.30f && temp <= 0.80f)  b = BiomeType.Forest;
            else                                                     b = BiomeType.Plains;

            tile.SetBiome(b, tile.Elevation, NeighborBiomes(tile));
        }
    }

    /// <summary>
    /// Maps each entry of <paramref name="vals"/> to [0,1] by its sorted rank (idx/(n-1)),
    /// turning any distribution into a uniform field. Deterministic: ties break by original
    /// index so the same world seed always yields identical normalized values. O(n log n).
    /// </summary>
    static float[] RankNormalize(float[] vals)
    {
        int n = vals.Length;
        var result = new float[n];
        if (n == 0) return result;
        if (n == 1) { result[0] = 0.5f; return result; }

        var order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;
        System.Array.Sort(order, (a, b) =>
        {
            int c = vals[a].CompareTo(vals[b]);
            return c != 0 ? c : a.CompareTo(b);   // stable, deterministic tiebreak
        });

        float denom = n - 1;
        for (int r = 0; r < n; r++) result[order[r]] = r / denom;
        return result;
    }

    /// <summary>
    /// Desert→Oasis post-pass (run AFTER PlaceInteriorLakes so "adjacent to Lake/River" can
    /// fire — audit M1). A desert tile becomes Oasis if adjacent to Lake/River OR with a 4%
    /// chance, provided it has no Oasis neighbour. Capped at ~1/25 of desert tiles.
    /// </summary>
    void AssignOasis()
    {
        var rng = new System.Random(_seed + 311);

        var deserts = new List<HexTile>();
        foreach (var t in _territories)
            if (t.Type == TerritoryType.Land && t.Biome == BiomeType.Desert)
                deserts.Add(t);

        int cap = Mathf.Max(1, deserts.Count / 25);
        Shuffle(deserts, rng);

        int placed = 0;
        foreach (var t in deserts)
        {
            if (placed >= cap) break;

            bool adjWater = false, adjOasis = false;
            foreach (var nb in t.Neighbors)
            {
                if (nb.Type == TerritoryType.Lake || nb.Type == TerritoryType.River) adjWater = true;
                if (nb.Biome == BiomeType.Oasis) adjOasis = true;
            }
            if (adjOasis) continue;

            bool make = adjWater || rng.NextDouble() < 0.04;
            if (!make) continue;

            t.SetBiome(BiomeType.Oasis, t.Elevation, NeighborBiomes(t));
            placed++;
        }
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

    // ── Resource distribution (biome-driven; replaces AssignResources) ──────────

    /// <summary>
    /// Per-biome resource table (P2_DESIGN §1.5). Skips the centre tile, wall mountains
    /// (Mine-only), and water. Passable foothills (IsMountain && !IsWall) get Rock so
    /// they are economically meaningful. Hills/foothill Rock probability tuned DOWN
    /// (audit M-g) so Stone doesn't flood the map.
    /// </summary>
    void AssignBiomeResources()
    {
        var rng       = new System.Random(_seed + 99);
        int centreIdx = GetAbsoluteCentreTile()?.Index ?? -1;

        foreach (var t in _territories)
        {
            if (t.Type != TerritoryType.Land) continue;
            if (t.Index == centreIdx)         continue;
            if (t.IsWall)                      continue;   // wall mountain → Mine-only, no resource

            // Passable foothill (lone / opened mountain): Rock, prob tuned to 0.60 (was 1.0 — M-g)
            if (t.IsMountain)
            {
                if (rng.NextDouble() < 0.60) t.SetResource(ResourceType.Rock, 8 + rng.Next(7));  // 8–14
                continue;
            }

            switch (t.Biome)
            {
                case BiomeType.Plains: if (rng.NextDouble() < 0.50) t.SetResource(ResourceType.Wheat, 3 + rng.Next(6)); break; // 3–8
                case BiomeType.Forest: if (rng.NextDouble() < 0.85) t.SetResource(ResourceType.Tree,  5 + rng.Next(8)); break; // 5–12
                case BiomeType.Hills:  if (rng.NextDouble() < 0.45) t.SetResource(ResourceType.Rock,  5 + rng.Next(6)); break; // 5–10 (was 0.70 — M-g)
                case BiomeType.Oasis:                               t.SetResource(ResourceType.Wheat, 8 + rng.Next(5)); break; // 8–12, prob 1.0
                case BiomeType.Desert: if (rng.NextDouble() < 0.10) t.SetResource(ResourceType.Wheat, 2 + rng.Next(3)); break; // 2–4
                case BiomeType.Tundra: if (rng.NextDouble() < 0.12) t.SetResource(ResourceType.Tree,  2 + rng.Next(3)); break; // 2–4
            }
        }
    }

    // ── Mountain ranges (GenerateMountains, P2_DESIGN §2) ───────────────────────

    /// <summary>
    /// Ridge-walk mountain generation. Picks 2–5 high-elevation seeds, walks momentum
    /// ridges (≤60°/step), adds spurs and shoulders, truncates to a ≤12%-of-land budget,
    /// computes ChainDepth/height/snow, and forms wall (range) vs passable-foothill (lone)
    /// hexes. Centre patch (radius 2) is protected so the capital stays reachable.
    /// rng = _seed + 4242. Mountains overwrite Hills → Mountain via SetMountain.
    /// </summary>
    void GenerateMountains()
    {
        var rng = new System.Random(_seed + 4242);

        int land = 0;
        foreach (var t in _territories) if (t.Type == TerritoryType.Land) land++;
        int budget = Mathf.FloorToInt(land * 0.12f);          // hard ≤12% cap
        if (budget < 1) return;

        // Protect centre + BFS radius 2 (capital site stays mountain-free)
        var center  = GetAbsoluteCentreTile();
        var protect = new HashSet<HexTile>();
        {
            var pq = new Queue<(HexTile, int)>();
            protect.Add(center); pq.Enqueue((center, 0));
            while (pq.Count > 0)
            {
                var (cur, d) = pq.Dequeue();
                if (d >= 2) continue;
                foreach (var nb in cur.Neighbors)
                    if (protect.Add(nb)) pq.Enqueue((nb, d + 1));
            }
        }

        // Seeds: land, elev ≥ 0.80 (post-B1 = top 20%), ≥3 hops from water, not protected.
        // B2 HARDENING — guarantee ranges form when land is sufficient:
        //   1. primary: high-elevation deep-interior tiles (elev≥0.80, hops≥3).
        //   2. fallback: if none, take the highest-Elevation deep-interior tiles regardless
        //      of the absolute threshold (sort desc elevation picks the highest).
        //   3. relax: if still none, allow hops≥2 (small continents with shallow interior).
        var seedCands = new List<HexTile>();
        foreach (var t in _territories)
            if (t.Type == TerritoryType.Land && t.Elevation >= 0.80f
                && MinHopsToWater(t) >= 3 && !protect.Contains(t))
                seedCands.Add(t);
        if (seedCands.Count == 0)
            foreach (var t in _territories)
                if (t.Type == TerritoryType.Land && MinHopsToWater(t) >= 3 && !protect.Contains(t))
                    seedCands.Add(t);
        if (seedCands.Count == 0)
            foreach (var t in _territories)
                if (t.Type == TerritoryType.Land && MinHopsToWater(t) >= 2 && !protect.Contains(t))
                    seedCands.Add(t);
        seedCands.Sort((a, b) =>
        {
            int c = b.Elevation.CompareTo(a.Elevation);
            return c != 0 ? c : a.Index.CompareTo(b.Index);   // deterministic tiebreak
        });

        int rangeTarget = 2 + rng.Next(4);                     // 2–5 ranges
        var seeds = new List<HexTile>();
        foreach (var c in seedCands)
        {
            if (seeds.Count >= rangeTarget) break;
            bool tooClose = false;
            foreach (var s in seeds) if (HopDist(c, s, 4) < 4) { tooClose = true; break; }
            if (!tooClose) seeds.Add(c);
        }
        if (seeds.Count == 0) return;

        var mtn        = new HashSet<HexTile>();
        var ridgeHexes = new List<HexTile>();                  // spine ∪ spurs (thicken sources)

        foreach (var seed in seeds)
        {
            var spine = RidgeWalk(seed, mtn, protect, rng);
            ridgeHexes.AddRange(spine);
            AddSpurs(spine, mtn, ridgeHexes, protect, rng);
        }
        Thicken(ridgeHexes, mtn, protect, rng);

        // Truncate to budget — drop lowest-elevation first (Index tiebreak for determinism).
        if (mtn.Count > budget)
        {
            var all = new List<HexTile>(mtn);
            all.Sort((a, b) =>
            {
                int c = a.Elevation.CompareTo(b.Elevation);
                return c != 0 ? c : a.Index.CompareTo(b.Index);
            });
            int remove = all.Count - budget;
            for (int i = 0; i < remove; i++) mtn.Remove(all[i]);
        }
        if (mtn.Count == 0) return;

        // ChainDepth: multi-source BFS from edge mountains (depth 0 = borders a non-mtn / map edge).
        var depth = new Dictionary<HexTile, int>();
        var dq    = new Queue<HexTile>();
        foreach (var m in mtn)
        {
            bool edge = m.Neighbors.Count < 6;
            if (!edge)
                foreach (var nb in m.Neighbors)
                    if (!mtn.Contains(nb)) { edge = true; break; }
            if (edge) { depth[m] = 0; dq.Enqueue(m); }
        }
        while (dq.Count > 0)
        {
            var cur = dq.Dequeue(); int d = depth[cur];
            foreach (var nb in cur.Neighbors)
                if (mtn.Contains(nb) && !depth.ContainsKey(nb)) { depth[nb] = d + 1; dq.Enqueue(nb); }
        }

        // Walls: flood-fill mtn into components; component ≥2 → all wall, lone hex → passable foothill.
        var visited = new HashSet<HexTile>();
        foreach (var m in mtn)
        {
            if (visited.Contains(m)) continue;
            var comp = new List<HexTile>();
            var cq   = new Queue<HexTile>();
            cq.Enqueue(m); visited.Add(m);
            while (cq.Count > 0)
            {
                var cur = cq.Dequeue();
                comp.Add(cur);
                foreach (var nb in cur.Neighbors)
                    if (mtn.Contains(nb) && visited.Add(nb)) cq.Enqueue(nb);
            }

            bool wall = comp.Count >= 2;
            foreach (var hex in comp)
            {
                int   d = depth.TryGetValue(hex, out var dv) ? dv : 0;
                float h = hex.Elevation + 0.12f * d;           // MountainHeight
                bool  snow = h >= 0.82f;                        // SNOWLINE
                hex.SetMountain(wall, snow, d, h);
            }
        }
    }

    /// <summary>One momentum ridge from a seed (length 4–9). Adds chosen hexes to mtn.</summary>
    List<HexTile> RidgeWalk(HexTile seed, HashSet<HexTile> mtn, HashSet<HexTile> protect, System.Random rng)
    {
        var spine = new List<HexTile>();
        int len   = 4 + rng.Next(6);                           // 4–9
        var cur   = seed;
        spine.Add(cur); mtn.Add(cur);

        // Initial heading: toward the highest-elevation land neighbour.
        Vector2 heading = Vector2.zero; float bestE = -1f;
        foreach (var nb in cur.Neighbors)
            if (nb.Type == TerritoryType.Land && nb.Elevation > bestE)
            { bestE = nb.Elevation; heading = Dir(cur, nb); }
        if (heading == Vector2.zero) return spine;

        for (int step = 1; step < len; step++)
        {
            HexTile best = null; float bestScore = float.MinValue; Vector2 bestDir = Vector2.zero;
            foreach (var nb in cur.Neighbors)
            {
                if (nb.Type != TerritoryType.Land) continue;
                if (mtn.Contains(nb) || protect.Contains(nb)) continue;
                var dir = Dir(cur, nb);
                float align = Vector2.Dot(heading, dir);
                if (align < 0.5f) continue;                    // within ±60° of heading
                float score = 0.6f * align + 0.4f * nb.Elevation;
                if (score > bestScore) { bestScore = score; best = nb; bestDir = dir; }
            }
            if (best == null) break;
            spine.Add(best); mtn.Add(best);
            heading = Vector2.Lerp(heading, bestDir, 0.5f);
            if (heading.sqrMagnitude > 1e-6f) heading = heading.normalized;
            cur = best;
        }
        return spine;
    }

    /// <summary>Per interior spine hex, 30% chance to side-walk a 2–3 long spur rotated ±60°.</summary>
    void AddSpurs(List<HexTile> spine, HashSet<HexTile> mtn, List<HexTile> ridgeHexes,
                  HashSet<HexTile> protect, System.Random rng)
    {
        for (int i = 1; i < spine.Count - 1; i++)
        {
            if (rng.NextDouble() >= 0.30) continue;
            var alongDir = Dir(spine[i - 1], spine[i + 1]);
            if (alongDir == Vector2.zero) continue;
            float sign = rng.Next(2) == 0 ? 1f : -1f;
            Vector2 dir = Rotate(alongDir, sign * 60f);

            int slen   = 2 + rng.Next(2);                      // 2–3
            var walker = spine[i];
            for (int s = 0; s < slen; s++)
            {
                HexTile best = null; float bestScore = float.MinValue; Vector2 bestDir = Vector2.zero;
                foreach (var nb in walker.Neighbors)
                {
                    if (nb.Type != TerritoryType.Land) continue;
                    if (mtn.Contains(nb) || protect.Contains(nb)) continue;
                    var d = Dir(walker, nb);
                    float align = Vector2.Dot(dir, d);
                    if (align < 0.5f) continue;
                    float score = 0.6f * align + 0.4f * nb.Elevation;
                    if (score > bestScore) { bestScore = score; best = nb; bestDir = d; }
                }
                if (best == null) break;
                mtn.Add(best); ridgeHexes.Add(best);
                dir = Vector2.Lerp(dir, bestDir, 0.5f);
                if (dir.sqrMagnitude > 1e-6f) dir = dir.normalized;
                walker = best;
            }
        }
    }

    /// <summary>Per ridge hex, 45% chance to promote its most-perpendicular land neighbour to a shoulder.</summary>
    void Thicken(List<HexTile> ridgeHexes, HashSet<HexTile> mtn, HashSet<HexTile> protect, System.Random rng)
    {
        var snapshot = new List<HexTile>(ridgeHexes);          // don't thicken shoulders we add this pass
        foreach (var hex in snapshot)
        {
            if (rng.NextDouble() >= 0.45) continue;

            // Local ridge axis = average direction to neighbouring mountains.
            Vector2 axis = Vector2.zero;
            foreach (var nb in hex.Neighbors) if (mtn.Contains(nb)) axis += Dir(hex, nb);
            if (axis.sqrMagnitude < 1e-6f) continue;
            axis = axis.normalized;

            HexTile best = null; float bestPerp = -1f;
            foreach (var nb in hex.Neighbors)
            {
                if (nb.Type != TerritoryType.Land) continue;
                if (mtn.Contains(nb) || protect.Contains(nb)) continue;
                var d = Dir(hex, nb);
                float perp = 1f - Mathf.Abs(Vector2.Dot(axis, d)); // higher = more perpendicular
                if (perp > bestPerp) { bestPerp = perp; best = nb; }
            }
            if (best != null) mtn.Add(best);
        }
    }

    /// <summary>
    /// Ensures all passable tiles stay one connected component AFTER walls are set, by opening
    /// the lowest-elevation wall hex bordering a stranded (non-largest) component
    /// (ClearMountainWall → stays IsMountain as a "pass"). AUDIT B2: if no openable wall borders
    /// any stranded component (i.e. it is split off by WATER, not walls), break and let the water
    /// EnsureConnectivity pass handle it — this can never infinite-loop.
    /// </summary>
    void EnsureMountainConnectivity()
    {
        int safety = 0;
        while (safety++ < 100000)
        {
            // Label passable components.
            var compId   = new Dictionary<HexTile, int>();
            var compSize = new List<int>();
            foreach (var t in _territories)
            {
                if (!t.IsPassable || compId.ContainsKey(t)) continue;
                int id = compSize.Count, sz = 0;
                var q = new Queue<HexTile>(); q.Enqueue(t); compId[t] = id;
                while (q.Count > 0)
                {
                    var c = q.Dequeue(); sz++;
                    foreach (var nb in c.Neighbors)
                        if (nb.IsPassable && !compId.ContainsKey(nb)) { compId[nb] = id; q.Enqueue(nb); }
                }
                compSize.Add(sz);
            }
            if (compSize.Count <= 1) break;

            // Largest = "main"; we erode walls bordering everything else toward it.
            int main = 0;
            for (int i = 1; i < compSize.Count; i++) if (compSize[i] > compSize[main]) main = i;

            HexTile bestWall = null; float bestElev = float.MaxValue;
            foreach (var t in _territories)
            {
                if (!(t.IsMountain && t.IsWall)) continue;
                bool bordersStranded = false;
                foreach (var nb in t.Neighbors)
                    if (nb.IsPassable && compId.TryGetValue(nb, out var id) && id != main)
                    { bordersStranded = true; break; }
                if (bordersStranded && t.Elevation < bestElev) { bestElev = t.Elevation; bestWall = t; }
            }

            if (bestWall == null) break;   // B2 guard: split by water → defer to water pass
            bestWall.ClearMountainWall();
        }
    }

    // ── Coastal shores (ClassifyShores, P2_DESIGN §3, visual-only) ──────────────

    /// <summary>
    /// For each ocean tile adjacent to ≥1 land tile, picks a shore type from the dominant
    /// land-neighbour biome: Rocky for Hills/Mountain, Sandy otherwise. Probabilistic
    /// exception: a coastal mountain neighbour → BlackSand 12% of the time. rng = _seed + 808.
    /// </summary>
    void ClassifyShores()
    {
        var rng = new System.Random(_seed + 808);
        foreach (var t in _territories)
        {
            if (t.Type != TerritoryType.Ocean) continue;

            var counts = new int[8];                  // BiomeType has 8 values (None..Oasis)
            int landNb = 0; bool anyMtn = false;
            foreach (var nb in t.Neighbors)
            {
                if (nb.Type != TerritoryType.Land) continue;
                landNb++;
                if (nb.IsMountain) anyMtn = true;
                counts[(int)nb.Biome]++;
            }
            if (landNb == 0) continue;

            // Dominant land biome (skip None=0; lowest enum index wins ties — deterministic).
            BiomeType dom = BiomeType.Plains; int best = 0;
            for (int b = 1; b < 8; b++) if (counts[b] > best) { best = counts[b]; dom = (BiomeType)b; }

            ShoreType shore = (dom == BiomeType.Hills || dom == BiomeType.Mountain)
                ? ShoreType.Rocky
                : ShoreType.Sandy;

            if (anyMtn && rng.NextDouble() < 0.12) shore = ShoreType.BlackSand;
            t.SetShore(shore);
        }
    }

    // ── Final transition pass (P2_DESIGN §1 / audit M4) ─────────────────────────

    /// <summary>
    /// FINAL neighbour-aware visual edge blend, run AFTER mountains + shores are finalized so
    /// each land tile blends against its true final neighbour biomes (not stale classification).
    /// </summary>
    void ApplyTransitions()
    {
        foreach (var t in _territories)
        {
            if (t.Type != TerritoryType.Land) continue;
            t.ApplyTransitions(NeighborBiomes(t));
        }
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
        // Include passable foothills (IsMountain && !IsWall) so they can be owned + ticked
        // (audit B1 — else Mines are unbuildable). Exclude WALL mountains (neutral, impassable).
        foreach (var t in _territories)
            if (t.Type == TerritoryType.Land && !t.IsWall) landTiles.Add(t);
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
                            && !nb.IsWall && !cands.Contains(nb))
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
            _borderMat       = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color"));
            _borderMat.color = new Color(0.90f, 0.12f, 0.12f, 0.55f);   // semi-transparent red
            _borderMat.renderQueue = 3100;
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
            lr.widthMultiplier = 0.12f;                 // thin red union outline
            lr.sortingOrder    = 5;
            lr.sharedMaterial  = _borderMat;
            lr.positionCount   = outline.Length;
            for (int i = 0; i < outline.Length; i++)   // STEP B — ride the owned tiles' raised tops
                lr.SetPosition(i, new Vector3(outline[i].x, TopYAtVertex(component, outline[i]) + 0.18f, outline[i].z));
        }

        // Dashed borders between ADJACENT OWNED territories (different groups).
        var drawn = new HashSet<long>();
        foreach (var t in ownedList)
        {
            int N = t.WorldPoly.Length;
            foreach (var nb in t.Neighbors)
            {
                if (!ownedSet.Contains(nb)) continue;
                if (nb.Group != null && nb.Group == t.Group) continue;  // same territory → grey rim
                long key = ((long)Mathf.Min(t.Index, nb.Index) << 32) | (uint)Mathf.Max(t.Index, nb.Index);
                if (!drawn.Add(key)) continue;
                for (int i = 0; i < N; i++)
                {
                    var A = t.WorldPoly[i];
                    var B = t.WorldPoly[(i + 1) % N];
                    // STEP B — anchor the dashes to the higher of the two adjacent tile tops.
                    if (SharesEdge(nb, A, B)) { DrawDashedEdge(A, B, Mathf.Max(t.TopY, nb.TopY)); break; }
                }
            }
        }

        // After redrawing ownership, update which unowned groups are encircled
        RefreshEncircledBorders();
    }

    /// <summary>STEP B — top Y at a union-outline vertex = max TopY of owned tiles touching it.</summary>
    static float TopYAtVertex(List<HexTile> tiles, Vector3 v)
    {
        const float SQ = 0.01f;
        float best = HexTile.FACE_BASELINE; bool found = false;
        foreach (var t in tiles)
        {
            if (t == null || t.WorldPoly == null) continue;
            foreach (var c in t.WorldPoly)
                if ((c - v).sqrMagnitude < SQ) { if (!found || t.TopY > best) { best = t.TopY; found = true; } break; }
        }
        return best;
    }

    static bool SharesEdge(HexTile nb, Vector3 A, Vector3 B)
    {
        const float SQ = 0.01f;
        int M = nb.WorldPoly.Length;
        for (int j = 0; j < M; j++)
        {
            var nA = nb.WorldPoly[j];
            var nB = nb.WorldPoly[(j + 1) % M];
            if ((nA - B).sqrMagnitude < SQ && (nB - A).sqrMagnitude < SQ) return true;
        }
        return false;
    }

    void DrawDashedEdge(Vector3 A, Vector3 B, float topY)
    {
        if (_dashMat == null)
        {
            _dashMat = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color"));
            _dashMat.color = new Color(0.10f, 0.10f, 0.10f, 0.55f);   // semi-transparent
            _dashMat.renderQueue = 3100;
        }
        Vector3 a = new Vector3(A.x, topY + 0.16f, A.z);   // STEP B — ride the raised tops
        Vector3 b = new Vector3(B.x, topY + 0.16f, B.z);
        Vector3 dir = b - a; float len = dir.magnitude;
        if (len < 0.01f) return;
        Vector3 d = dir / len;
        const float dash = 0.18f, gap = 0.14f;
        float step = dash + gap;
        for (float s = 0.05f; s + dash < len; s += step)
        {
            var seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(seg.GetComponent<Collider>());
            seg.transform.SetParent(_borderContainer.transform, false);
            seg.transform.position   = a + d * (s + dash * 0.5f);
            seg.transform.rotation   = Quaternion.LookRotation(d, Vector3.up);
            seg.transform.localScale = new Vector3(0.06f, 0.02f, dash);
            seg.GetComponent<Renderer>().sharedMaterial = _dashMat;
        }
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

        // Continent contour: same 5-octave low-frequency field as before (audit M-c:
        // ContourNoise generalised into Fractal, seedOff 0 reproduces the original).
        return Fractal(site, w, h, seed, 0, 5, 1.2f, 2.3f, 0.45f) > thr;
    }

    /// <summary>
    /// Generalised fractal Perlin field over the normalised map site (replaces ContourNoise).
    /// <paramref name="seedOff"/> offsets the noise domain so independent fields (elevation,
    /// moisture, continent contour) decorrelate deterministically off <see cref="_seed"/>.
    /// Returns a value in ~[0,1]. seedOff 0 / oct 5 / freq0 1.2 / lac 2.3 / gain 0.45 == the
    /// original ContourNoise.
    /// </summary>
    static float Fractal(Vector2 site, float w, float h, int seed,
                         int seedOff, int oct, float freq0, float lac, float gain)
    {
        float px = site.x / w, py = site.y / h;
        int   s  = (seed + seedOff) % 997;
        float ox = s * 0.137f + 20f, oy = s * 0.113f + 40f;
        float noise = 0f, amp = 1f, freq = freq0, total = 0f;
        for (int o = 0; o < oct; o++)
        {
            noise += Mathf.PerlinNoise(ox + px * freq, oy + py * freq) * amp;
            total += amp; freq *= lac; amp *= gain;
        }
        return total > 0f ? noise / total : 0f;
    }

    // ── Phase-2 helpers ─────────────────────────────────────────────────────────

    /// <summary>Current neighbour biomes of <paramref name="t"/> (fixed neighbour order).</summary>
    static List<BiomeType> NeighborBiomes(HexTile t)
    {
        var list = new List<BiomeType>(t.Neighbors.Count);
        foreach (var nb in t.Neighbors) list.Add(nb.Biome);
        return list;
    }

    /// <summary>Normalised XZ direction from one tile to another (zero if coincident).</summary>
    static Vector2 Dir(HexTile from, HexTile to)
    {
        var p = to.transform.position - from.transform.position;
        var v = new Vector2(p.x, p.z);
        return v.sqrMagnitude > 1e-6f ? v.normalized : Vector2.zero;
    }

    /// <summary>Rotate a 2D vector by <paramref name="deg"/> degrees (CCW in XZ).</summary>
    static Vector2 Rotate(Vector2 v, float deg)
    {
        float r = deg * Mathf.Deg2Rad, cs = Mathf.Cos(r), sn = Mathf.Sin(r);
        return new Vector2(v.x * cs - v.y * sn, v.x * sn + v.y * cs);
    }

    /// <summary>BFS hop distance between two tiles, capped at <paramref name="cap"/>.</summary>
    static int HopDist(HexTile a, HexTile b, int cap)
    {
        if (a == b) return 0;
        var vis = new HashSet<HexTile> { a };
        var q   = new Queue<(HexTile, int)>(); q.Enqueue((a, 0));
        while (q.Count > 0)
        {
            var (cur, d) = q.Dequeue();
            if (d >= cap) continue;
            foreach (var nb in cur.Neighbors)
            {
                if (nb == b) return d + 1;
                if (vis.Add(nb)) q.Enqueue((nb, d + 1));
            }
        }
        return cap;
    }

    // ── Utility ───────────────────────────────────────────────────────────────

    static void Shuffle<T>(List<T> list, System.Random rng)
    {
        for (int i = list.Count - 1; i > 0; i--)
        { int j = rng.Next(i+1); var tmp = list[i]; list[i] = list[j]; list[j] = tmp; }
    }
}
