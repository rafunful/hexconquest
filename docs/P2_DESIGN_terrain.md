# P2 Terrain System Design (agent output, 2026-06-24) — pre-audit

Additive to P1 data model. All rng seeded off HexGrid._seed (deterministic). Touches HexTile, HexGrid, HexTileArt, TerritoryGroup, GameManager, SettlementData. HexPathfinder UNCHANGED (honors IsPassable).

## 0. New enums + HexTile fields
`enum BiomeType:byte{None=0,Plains,Forest,Hills,Mountain,Desert,Tundra,Oasis}` (None=water; Mountain set by mtn pass).
`enum ShoreType:byte{None=0,Sandy,Rocky,BlackSand}`. Snow = flag on Mountain tile, not a biome.
New HexTile fields: Biome, Shore, Elevation[0..1], Moisture, Temperature, IsMountain, IsWall, Snow, ChainDepth(int BFS dist from mtn edge), MountainHeight(=Elevation+0.12*ChainDepth).
**IsPassable => (Type==Land||IsFord) && !IsWall** — single switch; pathfinder/connectivity/hover/CanBuild all honor walls automatically.
Mutators: SetBiome(b)→ApplyBiomeColor; SetNoise(e,m,t); SetShore(s); SetMountain(wall,snow,chainDepth,height)→Biome=Mountain+ApplyMountainVisual; ClearMountainWall()→IsWall=false (keeps IsMountain → "pass").

## 1. Biome model
Noise (HexGrid, per land tile), generalize ContourNoise→Fractal(site,seedOff,oct,freq0,lac,gain), seed-offset Perlin:
- elevation=Fractal(500,5,1.6,2.2,0.5); moisture=Fractal(900,4,2.0,2.0,0.55); latitude=abs(MapSite.y/H-0.5)*2; temperature=Clamp01((1-lat)-0.35*elev+0.10*(moist-0.5)). SetNoise per land tile.
Land/Ocean unchanged (IsContinent); center patch forced land.
Decision tree (land only, in order): elev>=0.78→Hills; temp<=0.24→Tundra; temp>=0.62&&moist<0.30→Desert; moist>=0.55&&temp∈[0.30,0.78]→Forest; else→Plains. Mountains overwrite Hills→Mountain only on ridge-walked hexes.
Oasis post-pass (rng _seed+311): Desert tile→Oasis if adj Lake/River OR 4% chance, no Oasis neighbor; cap ~1/25 desert tiles.
Color/texture: HexTileArt.ForBiome(b) + new generators Hills/Mountain/Sand/Snow/Tundra/Oasis + ForShore. Tints (×grayscale tex): Plains(.55,.69,.38)Grass; Forest(.20,.45,.22); Hills(.52,.55,.40); Mountain(.50,.50,.54); Mtn+Snow(.92,.94,.98); Desert(.84,.74,.48)Sand; Tundra(.74,.78,.76); Oasis(.30,.62,.34).
ApplyBiomeColor sets _currentTint + _faceMat.mainTexture=ForBiome (Snow tex if Snow). REPLACES old TerritoryGroup-green + ForResource path: SetTerritoryColor texture path neutered; TerritoryGroup.Init calls m.ApplyBiomeColor() not green tint; SetResource STOPS overriding mainTexture (delete that block) — resource icon prop still spawns.
Resources by biome (AssignBiomeResources replaces AssignResources; rng _seed+99; skip center/Walls/water): Plains→Wheat .50 (3-8); Forest→Tree .85 (5-12); Hills→Rock .70 (5-10); Mountain foothill(!IsWall)→Rock 1.0 (8-14); Oasis→Wheat 1.0 (8-12); Desert→Wheat .10 (2-4); Tundra→Tree .12 (2-4); Mtn IsWall→none (Mine-only). ResourceType enum unchanged (Wheat/Tree/Rock→Food/Wood/Stone; no economy change).

## 2. Mountain ranges (GenerateMountains, on large hexes)
"3-small-hex-wide" = ART instruction (per-hex ridge mesh fills ring-in+center+ring-out, deferred to P3); data layer = chain of IsMountain hexes, thickened 1-2 wide.
Consts: SEED_UPLIFT .80; BUDGET_FRAC .12; RANGES 2-5; LEN 4-9; TURN_MAX 60°; SEED_SPACING 4; SPUR_PROB .30; THICKEN_PROB .45; SNOWLINE .82; CASTLE_PROTECT_R 2. rng _seed+4242.
2.1 budget=floor(land*.12); protect=center+BFS r2; seeds=land elev>=.80 & MinHopsToWater>=3 & !protect, sorted desc elev; pick 2-5 rejecting within 4 hops of chosen.
2.2 ridge-walk per seed: length 4-9; initial heading=dir to highest-elev neighbor; each step: collect spine; candidates=land neighbors not mtn/spine/protect with bearing within 60° of heading; pick max(0.6*alignment+0.4*elev); heading=lerp(heading,dirChosen,0.5).normalized. Spur: per interior spine hex SPUR_PROB→side-walk len 2-3 rotated ±60°.
2.3 thicken: per spine/spur hex THICKEN_PROB→promote most-perpendicular neighbor (shoulder); skip protect/water/existing. Collect M=spine∪spurs∪shoulders, truncate to budget (drop lowest-elev first).
2.4 ChainDepth=multi-source BFS from edge mtns (depth0=has non-mtn land neighbor); height=elev+0.12*depth; snow=height>=SNOWLINE; SetMountain(wall,snow,depth,height).
2.5 walls: flood-fill M into components; component>=2 hexes→all wall=true; lone hex→IsMountain but passable (pass/foothill, Mine-buildable).
2.6 EnsureMountainConnectivity (BEFORE grouping, AFTER walls): BFS passable tiles; while >1 component, open lowest-elev boundary wall hex (ClearMountainWall→stays IsMountain as "pass"), re-BFS. Center patch mtn-free so capital reachable.
2.7 ApplyMountainVisual (data-layer for now; full mesh P3): retexture face + taller side extrusion topY=0.05+0.30*MountainHeight; Snow tint for cores; expose ChainDepth+heading for P3 mesh.

## 3. Coasts (ClassifyShores, after mountains, visual-only, rng _seed+808)
Ocean tile adj >=1 land: dominantBiome of land neighbors → base Sandy(Desert/Plains/Oasis)/Rocky(Hills/Mountain)/Sandy(forest/tundra default). Exceptions: any land neighbor IsMountain & rng<.12→BlackSand; else Sandy & rng<.10→yellow-sand variant (Sandy enum lighter tint). SetShore retextures ocean face (lerp toward shore tint ×depth t): Sandy(.86,.78,.54); Rocky(.45,.45,.48); BlackSand(.16,.15,.18). Still Ocean (impassable).

## 4. Settlement-placement hooks (minimal; P1 model untouched)
4.1 CanBuildSettlement: water/lake/wall blocked by IsPassable; Mine kind→only if hex.IsMountain (passable foothill); Town/Keep→if hex.IsMountain return false.
4.2 Desert/Tundra cost ×1.5 via EffectiveCost(k,tier,hex) returning a STRUCT COPY (no shared-table mutation) with BiomeCostMult; use in CanBuildSettlement/StartSettlement/UI display.
4.3 New SettleKind.Mine=3 (None stays 255); append 5 Mine tiers (index (int)kind*5+(tier-1) still works). Mine=Stone income/no housing/small upkeep/modest def. ADD int StoneIncome to SettlementTier (additive default 0; only Mine branch of Tick reads it: Stone+=...). Chooser surfaces Mine only when hex.IsMountain.
4.4 CanFoundCapital += !army.CurrentTile.IsMountain; start-army spawn filter += !IsMountain. Center patch mtn-free → no softlock.

## 5. Pipeline order (HexGrid.Awake, replaces current §3-6)
ClassifyBiomes (replaces ClassifyTerrain) → AssignOasis → PlaceInteriorLakes → GenerateMountains → EnsureMountainConnectivity → EnsureConnectivity(water) → FormLakeBodies → ApplyOceanGradient → ClassifyShores → AssignBiomeResources → FormTerritoryGroups.
FormTerritoryGroups: exclude mountains (`if(t.Type!=Land||t.IsMountain)continue;`, don't grow into mtn neighbors, straggler-absorb skips mtns). Mountains = neutral/unclaimed.
Pathfinder/connectivity confirmed: all key off IsPassable; no pathfinder edit.

## 6. Risks
Sealed continents→EnsureMountainConnectivity before grouping+water. Capital on mtn→protect patch+CanFoundCapital guard+spawn filter. ≤12% cap hard-enforced (truncate, connectivity only flips wall→false). Determinism→seed offsets (4242/808/311/99)+seed Perlin. Perf 50×50 negligible. Biome-vs-group color: TerritoryGroup.Init must drop SetTerritoryColor green + delete ForResource override in SetResource. Mine StoneIncome additive. Oasis cap keeps deserts penalized.

## AUDIT RESOLUTIONS (folded 2026-06-24 — OVERRIDE conflicting text above; applies to BOTH P2 docs)
Audit verified all HexGrid method names exist (ClassifyTerrain:130, AssignResources:329, PlaceInteriorLakes:153, EnsureConnectivity:268, FormLakeBodies:352, ApplyOceanGradient:309, FormTerritoryGroups:394, GetAbsoluteCentreTile:685, MinHopsToWater:241, ContourNoise:769, _seed:48), SettlementTier is a struct (copy-safe EffectiveCost), index formula holds with Mine=3 (rows 15-19), shader is tex*_Color (RGB-bake premise sound).
- **B1 Mine unbuildable (mtns excluded from groups → never owned/ticked):** FormTerritoryGroups MUST INCLUDE passable foothills (lone `IsMountain && !IsWall`) so they can be owned + ticked; keep WALL mountains excluded. (Resolves the "neutral yet Mine-buildable" contradiction.)
- **B2 EnsureMountainConnectivity infinite loop (components split by water not walls):** add "no openable boundary wall → break" guard; defer remaining disconnection to the water EnsureConnectivity pass.
- **M1 AssignOasis before lakes exist:** move AssignOasis to AFTER PlaceInteriorLakes (so "adjacent to Lake/River" can fire).
- **M2 no material cache (batching claim void):** add `Dictionary<(BiomeType,int variant,int band),Material>` cache; SetBiome assigns the shared cached material to `_faceRenderer.sharedMaterial` (stop per-tile `new Material` for terrain faces). Without this the variant scheme has no perf benefit.
- **M3 cliff-color conflict (near-white face tint → grey cliffs):** give BuildSideExtrusion an explicit cliff-color param = biome representative color (NOT _faceMat.color); recolor TerritoryGroup.BuildSides from member biome color (avg/representative), NOT the green Palette.
- **M4 transitions must be a FINAL pass:** split SetBiome into (a) classify+base texture during ClassifyBiomes, (b) ApplyTransitions() final pass AFTER mountains+shores finalized (else a tile next to a future Mountain computes its edge vs stale "Hills").
- **M5 StoneIncome doesn't flow + Mine misclassified as Capital:** change `T(...)` signature to carry StoneIncome (update all 15 existing rows, default 0); add a MINE branch in AggregateRealm (accumulate BaseStone += s.StoneIncome, handle its own upkeep — do NOT let it fall into the capital else-branch); add `Stone += RoundUp(BaseStone*occupancy)` in Tick.
- **M6 ownership readability regression (green tint dropped):** make the owner inner-rim NON-optional AND desaturate/darken UNOWNED tiles, so owned-vs-neutral + group boundaries stay legible without the green face palette. Repoint graph-coloring to drive border-line tint only.
- **Minors:** M-a HexName biome-aware (UIManager:191 reads Resource only → mislabels Forest/Mountain as "Plains"); M-b thread EffectiveCost through StartUpgrade/CanUpgradeSettlement too (GameManager:436,443); M-c update ContourNoise→Fractal sole caller IsContinent:766; M-d drop 2× tiling in BOTH MakeTexMat:868 AND SetTerritoryColor:165; M-e reconcile mountain extrusion (raise face+top together, not face-at-0.05 + top-raised gap); M-f determinism note (_seed reseeded per Awake by design; HexSeed is position-based so same coord→same variant across worlds — acceptable); M-g tune Hills 0.70 / Mtn-foothill 1.0 Rock prob down (would flood Stone vs current 22-32%).
- **RECONCILED SetBiome signature:** `SetBiome(BiomeType biome, float e, IReadOnlyList<BiomeType> neighborBiomes)`; SetNoise(e,m,t) runs FIRST (stores Elevation), SetBiome consumes e=tile.Elevation. Transition selection deferred to ApplyTransitions().
- **CORRECTED PIPELINE:** ClassifyBiomes(elev→classify→base) → PlaceInteriorLakes → AssignOasis → GenerateMountains(overwrite Hills) → EnsureMountainConnectivity(guarded) → EnsureConnectivity(water) → FormLakeBodies → ApplyOceanGradient → ClassifyShores → ApplyTransitions(final, neighbor-aware) → AssignBiomeResources → FormTerritoryGroups(include passable foothills).

## File edits summary
HexTile: 2 enums, ~10 fields, IsPassable wall clause, Set*/Apply* methods, neuter SetTerritoryColor tex, drop ForResource override, taller mtn side-extrusion.
HexGrid: Fractal; ClassifyBiomes+AssignOasis; GenerateMountains+EnsureMountainConnectivity; ClassifyShores; AssignBiomeResources; FormTerritoryGroups skip mtns; new Awake order.
HexTileArt: Hills/Mountain/Sand/Snow/Tundra/Oasis + shore tex; ForBiome/ForShore.
TerritoryGroup: Init→ApplyBiomeColor not green.
GameManager: CanBuildSettlement guards+Mine; EffectiveCost/BiomeCostMult; CanFoundCapital mtn guard; spawn filter; Tick Mine/Stone branch.
SettlementData: SettleKind.Mine; 5 Mine rows; StoneIncome field; chooser/TreeName.
