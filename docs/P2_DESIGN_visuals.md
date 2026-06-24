# P2 Biome Visual Treatment Design (agent output, 2026-06-24) — pre-audit

## 0. THE architectural unlock
Current flat look = textures are GRAYSCALE (R=G=B), all color from tint → `tex2D*_Color` can only darken/lighten one hue/hex. Fix WITHOUT shader change: bake FULL-COLOR RGB pixel-art into _MainTex, drive tint near-white (shader already multiplies full RGB). Tint repurposed for per-hex variation + elevation banding only.
Ownership consequence: face tint currently encodes territory-group green; colored biome textures + green multiply = corrupted biome color. → **face = biome color; ownership = existing colored border LineRenderers** (TerritoryGroup.BuildBorderLine) + optional faint owner inner rim. COORDINATION POINT with terrain agent (both say drop green face tint).
Resolution: SZ 16→48 (or 64), keep Point+Repeat, drop tiling 2×→1× (1 crisp 48px pattern/hex, no mid-face seam). 48²RGB24≈6.9KB; full set <0.5MB. Patterns must be EDGE-TILEABLE (wrap features within r of edge by ±SZ).

## 1. Per-biome identity (48×48 deterministic LCG seed; CircleRGB/RippleBand/Speckle helpers)
- **Forest(wood)**: canopy #1C3A1A/#2E5A27/#4E8A3C, NW-highlight #69A648; 9-12 overlapping lit blobs r5-8, NW light (-1,0,-1); raised mass.
- **Plains(food)**: grass #6FA64C/#82B85C/#557F38; speckle + wind sine streaks; wheat variant gold heads #D8B24A dashes; flat.
- **Hills(stone)**: grass-cap #7A9A4E + rock #9A8A6A/#6E6048; 3-4 diagonal terrace bands + 3-4 boulders; taller extrusion, crest +12%.
- **Mountains(stone/wall)**: rock #8A8A92/#54545E/lit #B4B4C0, snow #EDF2F7; angular facets (NW lit/SE shadow) + chiseled seam; snow top 30% when Snow flag; tallest extrusion; 3-wide share facet orientation.
- **Desert**: sand #D7BF77/#C2A458/#E8D69A; dune sine ripples period~7 + pebbles + cracks; no green; flat warm.
- **Tundra**: scrub #9AA890/#84907E + frost #C6D0C6 + lichen #5E6A56; mottled speckle + frost blobs; desaturated.
- **Snow**: #E6EDF3/#C4D0DC + sparkle #FFFFFF + rock #6A6E76; drift bands + sparkles.
- **Oasis(food)**: lush #2FA85A + palm-dark #1C5C2E + water #2AA6C2 + sand-rim #D8C078; central pool (water-scroll hook) + sand rim + 4-6 palm fans; highest saturation = jewel.
- **Shore**: Sandy #E2CC86 dry→#CBB36A wet→foam #EAF3F5 gradient toward water; Rocky #7E8478/#5C625A + tide-pool + foam; BlackSand #34343C + sparkle #7A7A86 + foam. Full hexes, water-side edge logic.
- **Ocean/Lake/River** (animated §7): Ocean deep #0E2A66→#2A6AB0 + foam, keep ApplyOceanDepth as tint + baked wave bands; Lake calmer lighter; River directional flow ripples, ford=Sandy.

## 2. Intra-biome variation (4 seeded variants, batching-safe)
Per-hex deterministic HexSeed in InitHex: `h=(HexCol*73856093)^(HexRow*19349663); h^=h>>13; h*=2654435761; h^=h>>16`.
Bake variation INTO TEXTURE not tint: 4 variant textures/biome (variant=HexSeed&3), different scatter seed + baked ±8% brightness/hue jitter; cache `_forest[0..3]`. Same biome+variant share Material → batchable. Tint reserved for elevation (3 bands). Material count ~biomes13×variants4×bands3≈156 — trivial, static-batch/instanceable. Also rotate/flip UV per hex by HexSeed%4*90° to kill stamping. REPLACES TerritoryGroup per-renderer _Color jitter (which breaks batching).

## 3. Edge transitions
Land↔land: transition VARIANT texture — paint biome-A, ordered-dither (Bayer 4×4) increasing biome-B fraction over outer ~40% facing neighbor B; 6 edge-dir masks; cache key (biomeA,biomeB,edgeDirMask), LRU cap 64. No extra geometry.
Land↔water: shore hex IS the transition (full hex) — wet-band+foam fringe on water-facing edges, dither sand→grass on land edges.
Fallback: thin rim quad-strip (reuse BuildSideExtrusion loop Y≈+0.03) at neighbor color 50% (+1 batchable draw/boundary hex). Dither-texture is primary.

## 4. Elevation/relief shading
e∈[0,1] from uplift. Face tint quantized 3 bands: b={0.86,1.00,1.12}[band], tiny cool lift on peaks (band2 ×1.03 blue). Snow cap (e≥0.82||Snow)→snow-variant texture (grayscale-multiply can't whiten, so swap texture).
Side extrusion depth scales: `depth=Lerp(0.10,0.50,e); BuildSideExtrusion(poly,0,-depth)`; keep two-tone lit×0.56/dark×0.36. Peaks taller+brighter-topped, flanks dark → strong 2.5D tilt.

## 5. Readability = resource cue
Texture telegraphs resource: forest canopy→wood, hills/mtn→stone, plains wheat-dash/oasis pool→food, desert/tundra/snow bare→little. RETIRE floating primitive BuildResourceIcon blobs (favor terrain read; optional single small billboard only when ResourceValue high). Coordinate w/ P1 settlements: motifs LOW (≤0.15 height), desaturated, AVOID slot 0 (settlement zone, SpawnSettlementVisual scale BigRadius*1.1); settlement always brightest/tallest/most-saturated.

## 6. Ambient props (optional, capped)
Per biome tiny set (forest conifer, hills boulder, plains tuft, desert cactus, tundra shrub, mtn none, oasis in-texture). Only HexSeed%10<3 (~30%), seeded slots excluding slot 0 + settlement hexes, count 1+HexSeed%2 (cap 2). Shared material + GPU instancing; global cap ~3000; never on click/collider path.

## 7. Water animation (P3-ready, no pipeline break)
Water textures = horizontally-tileable wave bands. MIN (no shader edit): WaterAnimator MonoBehaviour on water group → material.mainTextureOffset += speed*dt (TRANSFORM_TEX applies offset). One shared mat/water type, 1 offset/frame, no batching loss. Ocean scroll SE ~0.03, Lake ~0.01, River along flow. Foam (P3): bake foam band into shore edge, scroll faster + MaterialPropertyBlock _Color sine shimmer. Optional shader ext (additive, document for P3): _ScrollSpeed Vector, vert o.uv+=_ScrollSpeed*_Time.y + 2nd parallax sample.

## 8. Perf + determinism
48×48 RGB24≈6.9KB; ~13 biomes×4 variants + transition cache 64 ≈116 tex ≈0.8MB (1.4MB at 64). No mipmaps, Repeat, lazy-cache like current `_grass??(...)`. Material count ~150 static-batch/instance. STOP per-renderer _Color jitter (TerritoryGroup 83-88) — fold into baked variants. Determinism: all keys off integer HexSeed + world _seed, no runtime Random; water _Time motion cosmetic only.

## Hook summary
HexTileArt: SZ→48, float[]→Color[], add SetRGB/CircleRGB/RippleBand/Speckle/Bayer; per-biome Make*(variant,seed); lazy [4] caches + transition-pair cache.
HexTile.InitHex: compute HexSeed, pick variant, pass elevation e.
HexTile.SetBiome(biome,e,neighborBiomes): biome tex+variant, 3-band tint, extrusion depth=lerp(0.10,0.50,e), edge-transition variant.
BuildSideExtrusion: bottomY by elevation (already param).
SetTerritoryColor/TerritoryGroup: stop multiplying biome by ownership green; ownership→border lines; remove per-hex _Color jitter.
Water: WaterAnimator → mainTextureOffset; optional _ScrollSpeed shader prop = P3 seam.

## CONVERGENCE w/ terrain design (both agree)
Both P2 designs independently say: drop the TerritoryGroup green face tint; biome owns the face. → Implement ownership as border lines only. This is the key shared decision to lock in the audit.
