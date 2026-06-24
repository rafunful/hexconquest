# P1 Settlement Procedural Art Spec (design agent output, 2026-06-24)

> Source-of-truth design for settlement/capital art. Audited before implementation.

## 0. Authoring space & geometry contract
All settlement art built inside whole-hex parent (`HexTile.SpawnWholeHexVisual`/`BuildCastleVisual`, localScale = BigRadius*1.1 ≈ 2.75). Author in normalized space where hex corner-radius ≈ 0.90 (matches existing BuildTown/BuildCity: rWall 0.74, ground 1.55). Normalized→world ×2.75.

Constants (normalized): HEX_R=0.90 (corner radius), HEX_AP=0.78 (apothem), SUB_R=0.28 (sub-hex), RING_D=0.56 (ring slot dist).

Slot centers (slot k>0 at angle 60*(k-1), matches HexTile.SlotLocalPos):
| slot | (x,z) | fill rank |
|---|---|---|
| 0 | (0,0) | 1 |
| 1 | (+0.56,0) | 2 |
| 4 | (−0.56,0) | 3 |
| 2 | (+0.28,+0.485) | 4 |
| 5 | (−0.28,−0.485) | 5 |
| 3 | (−0.28,+0.485) | 6 |
| 6 | (+0.28,−0.485) | 7 |

Footprint per tier = first N slots of `[0,1,4,2,5,3,6]`. Each filled slot = sub-hex r=0.28 packed with HouseCluster/wall/tower/palace.
Determinism: every builder takes `int seed` (pass HexTile.Index); `new System.Random(seed*9176+tier*31)`. House foot ≈ 0.11×0.13, floor h ≈ 0.10; sub-hex packs 4 (sparse)→8 (dense) houses, ~0.04 street gaps.

## 1. Helper inventory (BuildingArt.cs)
Keep Prim/PrimRot/Mat as authoring API but route geometry through a MeshBuilder accumulator (§5) → one baked mesh per settlement.

Enums/structs: `SettlementTree {Town,Keep,Capital}`, `RoofStyle {Gable,Hip,Flat,Thatch,Pavilion}`, `Palette {Color[] Roofs; Color WallA,WallB,StoneLight,StoneDark,Wood,Ground,Accent,Gold,Banner;}`.

Building blocks:
- `House(p,pos,yaw,foot,floors,wall,roof,style)` — wall box + pitched roof (2 angled slabs Gable/Hip, offset slab Thatch, flat cap Flat) + chimney prob + door/window via texture.
- `HouseCluster(p,slotCenter,subR,count,pal,rng)` — jittered 3×3/4×4 grid; per house random yaw ±12°, floors 1–3 by tier, wall WallA/WallB pick, roof Roofs[rng] pick, style by tier. **The density workhorse.**
- `Tower(p,pos,r,h,stone,roof,crenellated,conicalRoof)`
- `WallSegment(p,a,b,h,thick,stone,merlons)` — generalize existing WallBetween (+merlons).
- `CurtainWall(p,radius,h,thick,stone,merlons,towerCount,towerRoof)` — hex ring HexCorners(radius) + WallSegment/edge + Tower at N corners.
- `Gatehouse(p,pos,yaw,stone,roof)` — 2 flanking towers + arch + dark gate.
- `Donjon(p,pos,w,h,stone,dark,banner,bannerCol)` — central keep w/ merlons.
- `Palace(p,tier,pal)` — tier-scaled royal palace at slot 0. tier1 wooden hall (gable+banner, no dome); tier≥3 stone base + tall central block + golden Dome() + 4 corner turrets + royal banner. **Center landmark must read as palace.**
- `CivicLandmark(p,pos,tier,pal)` — Town center: church/town-hall/cathedral spire (NO royal banner/gold dome at low tier).
- Detail props: `MarketStall`, `Banner` (reuse pole+flag), `Well`, `Fountain`, `TreeProp`, `GroundPlate(p,r,col,tex)`.
- Low-poly prims (perf): `Dome(p,pos,r,h,col)` cached 8×3 hemisphere NOT Sphere; `Prism8(p,pos,r,h,col)` octagonal tower NOT Cylinder.
- Reuse as-is: `HexCorners(r)`, `Merlons(...)`.

Dispatch (replaces BuildTown/BuildCity/BuildCastleStruct):
`BuildSettlement(SettlementTree tree,int tier,GameObject parent,int seed)` — (1) shadow disc + GroundPlate; (2) lookup §2 row → slots, densities, wall flags, palace flag, palette; (3) CurtainWall first, then per-slot HouseCluster, then center Palace/CivicLandmark/Donjon, then Gatehouse + props; (4) CombineToSingleMesh.
Keep `BuildMesh(BuildingType,…)` as thin shim for legacy Castle case → `BuildSettlement(Keep,4,…)`.

## 2. Per-tier composition
Filled slots = first N of [0,1,4,2,5,3,6].

TOWN (money/pop, walls late, civic center, no royal banner):
| T | Name | Slots(N) | Houses/hex | Floors | Wall | Towers | Gate | Center | Palette |
|---|---|---|---|---|---|---|---|---|---|
|1|Small Town|{0}(1)|4|1|none|0|–|Well+1 stall|Wood|
|2|Large Town|{0,1,4}(3)|5|1–2|low wood fence|0|–|TownHall 2fl+stalls|LowMid|
|3|City|{0,1,4,2,5}(5)|6|2–3|low stone no merlons|2|small|Church+spire|Mid|
|4|Metropolis|all7|7|2–4|full stone|4|yes|Domed civic hall|High|
|5|Megalopolis|all7|8(+4fl blocks)|3–5|full stone|6|×2|Cathedral spire|High|

KEEP (fortified, walls dominate, barracks huts, banners):
| T | Name | Slots(N) | Barracks/hex | Wall | Towers | Gate | Center | Palette |
|---|---|---|---|---|---|---|---|---|
|1|Keep|{0}(1)|3|wooden palisade|0|–|small square Donjon|Wood/Stone|
|2|Bastion|{0,1,4}(3)|4|stone filled edges+merlons|2|–|taller Donjon|LowMid stone|
|3|Stronghold|{0,1,4,2,5}(5)|6|partial curtain+merlons|4|yes|big Donjon+banner|Mid stone|
|4|Fortress|all7|~12 bailey|full curtain+merlons|6|yes|tall multi-stage Donjon+banners|High stone|
|5|Citadel|all7|~16 bailey|double wall (outer r0.86+inner r0.50)|6 large+4 inner|twin|massive multi-turret Donjon|Finest stone|

CAPITAL (wooden→stone, royal palace center, 1→7 hexes):
| T | Name | Slots(N) | Houses/hex | Wall | Towers | Gate | Palace | Palette |
|---|---|---|---|---|---|---|---|---|
|I|Capital I|{0}(1)|3 huts|wooden palisade|0|–|Wooden great hall (gable+banner)|Wood|
|II|Capital II|{0,1,4}(3)|5|low stone|2|–|stone base+pitched roof+1 tower|Mixed|
|III|Capital III|{0,1,4,2,5}(5)|6|stone+merlons|4|yes|2 wings+central tower+courtyard|Mid stone|
|IV|Capital IV|all7|7|full curtain|6|yes|keep+golden dome+4 turrets+royal banner|High|
|V|Capital V|all7|8 fine|double wall|6+grand|grand|monumental domed block+4 spires+banner entrance|Finest+gold|

Center rule: when slot 0 holds Palace/Donjon/CivicLandmark, its cluster count reduced/omitted; surrounding slots stay packed so landmark reads as the heart.

## 3. Palettes (RGB 0–1 / hex)
Roofs (pick per-house): Terracotta #B5532E, Clay-orange #C46B3A, Warm brown #6E4A2E, Dark brown #4A3320, Slate #4A4F57, Blue-grey slate #5A6B7A, Weathered green-grey #56615A, Thatch gold #9C7B3F.
Walls: Plaster cream #D8C9A8, Timber beam #5A452E, Wood plank #8A6942, Stone light #B5B0A4, Stone mid #9E988E, Stone dark #76726A.
Accents: Gold #E0BC3D, Royal banner #D12929, Town banner #3366D1, dirt 0.52,0.47,0.36 / cobble 0.50,0.49,0.46 / fine paving 0.60,0.58,0.55.
Set→tier: Wood (T1/K1/CI) thatch+brown roofs, dirt. LowMid/Mixed (T2/K2/CII) plaster+timber, terracotta. Mid (T3/K3/CIII) +slate, cobble. High (T4–5/K4–5/CIV–V) ashlar, full roof set+blue-grey, capital +gold, fine paving.

## 4. Ultra-high-res pixel-art via procedural textures (no shader break)
Unlit pipeline = tex2D(_MainTex,uv)*tint → author GRAYSCALE detail, tint carries color. Add `BuildingTex` static class (mirror HexTileArt):
- 64×64 wall/roof (vs terrain 16×16), Point filter, Repeat, RGB24, no mip. 128×128 only for palace hero textures.
- Patterns (grayscale 0.5–1.0, never pure black): TileRoof (courses + per-tile shadow + brightness jitter), Thatch (vertical strands), Plaster (0.92 + speckle), Timberframe (plaster+dark beam grid), WoodPlank (column banding+grain), StoneAshlar (block courses+mortar), StoneRubble (Voronoi blobs), WindowsRow (dark window rects+warm sill upper rows).
- Per-roof variation w/o new tex: ONE TileRoof grayscale, variation = tint from Palette.Roofs[] + ±4% jitter. Shadows survive multiply.
- Noise = deterministic CPU hash baked at tex creation, quantized to few steps (crisp pixel look, zero runtime cost).
- UV: prims carry UVs; tile scale ~(2,2)…(4,4)/part (~2 courses/wall). Combined mesh bakes chosen region as atlas UVs (§5).
Keeps exact UnlitTintedTexture look; only richer textures + vertex-color tint variant.

## 5. Performance (MMO scale)
Current bottleneck: every piece CreatePrimitive (cube 24v, cylinder 88v, sphere 515v) + new Material each → no batching, heavy GC. Megalopolis ~55 houses ≈ 4k+ verts / ~150 GO / ~150 draw calls. Unacceptable.
1. **MeshBuilder accumulator, one mesh/settlement** — replace per-piece CreatePrimitive w/ AddBox/AddPrism8/AddDome/AddQuad appending transformed verts/uvs/vertex-colors; emit ONE Mesh+MeshRenderer. No child GO, no per-piece Material, ~0 GC.
2. **Bake tint→vertex colors + one atlas material → 1 draw call/settlement.** New shader `HexConquest/UnlitTexVertexColor` (clone UnlitTintedTexture, add COLOR semantic, frag = tex*i.color). Pack TileRoof/Plaster/Stone/Wood/Thatch/Window into one 512×512 atlas; Add* writes atlas-region UVs; realistic color in vertex color → full per-house variation at 1 material/1 draw call.
3. **Kill spheres/cylinders** — Dome = cached 8seg×3ring hemi (~33v); Prism8 = octagon (16v). Cache as shared templates, copy+transform verts.
4. **Vert budget/settlement (post-combine):** tier1 ≤400v, tier3 ≤1200v, tier5 ≤2500v. Cap cluster count; shared-wall blocks for 4-floor blocks.
5. **Distance LOD/impostor** — beyond N units swap to silhouette (footprint plate+landmark+outline) or billboard. Build mesh ONCE per tier change, never per frame; pool/cache combined meshes keyed (tree,tier), re-tint via vertex colors/MaterialPropertyBlock only.
6. **Faction coloring later** — reserve vertex-color channel or MaterialPropertyBlock _Color multiply for banners/trim per owner w/o rebuild.

## 6. Reuse vs replace
Reuse: entire icon system (RegisterIcon/GetIcon/MakeIconSprite/FillRect/Tri/Draw*Icon) + add tier-aware cases; HexCorners, Merlons; shadow disc (move into BuildSettlement); Prim/PrimRot authoring idiom + Mat (reimplement bodies onto MeshBuilder); MakeTexMat pattern (replicate for buildings → atlas + vertex-color shader); WallBetween→WallSegment(+merlons).
Replace/remove: BuildTown/BuildCity/BuildCastleStruct → delete (use BuildSettlement+table); all Sphere domes → Dome(); all Cylinder towers/poles → Prism8() (keep thin cylinders only for flagpoles); per-piece new Material → atlas+vertex color+combine; legacy district builders (Mine/Farm/Lumberyard/Fort/Tower/MageTower/Village) deletable per plan, BUT keep Castle→BuildSettlement(Keep,4) shim until ShowCamp/BuildCastleVisual/BuildTemporaryCamp callers repointed.
Caller touch-points: HexTile.SpawnWholeHexVisual + BuildCastleVisual call BuildSettlement(tree,tier,go,Index); BuildMesh switch loses settlement cases; unify parent scale to BigRadius*1.1 (capital currently 1.05); UIManager.HexName reads tier/name from new model.

## AUDIT RESOLUTIONS (folded in 2026-06-24 — these OVERRIDE conflicting text above)
- **B1 atlas vs tiling (was contradictory):** DROP the single 512×512 atlas. Use **~5 family materials with Repeat tiling** intact (roof, stone, wood/plaster-walls, ground, + 1 transparent banner/trim). Combine geometry into one submesh PER family material → **≤5-6 draw calls/settlement** (still vs ~150 today). Keep `mainTextureScale` per-part tiling via these per-family materials (matches existing MakeTexMat at HexTile.cs:950). No atlas-region UVs.
- **B2 vertex budget (was fantasy — combine cuts draw calls, NOT verts):** honest budgets: tier1 ≤600v, tier3 ≤2000v, tier5 ≤5000v. **Bake crenellation/merlons into a wall-top TEXTURE strip (notched alpha or dark-notch pattern), NOT cube geometry** — merlons-as-cubes were the silent vert killer (~1700v). Cap house cluster counts; merge multi-floor blocks into single taller boxes.
- **M1 ShowCamp(1):** do NOT route fortified camp → Keep,4 (wrong semantics/scale/cost). Keep `BuildTemporaryCamp` with its own LIGHT mesh; style 1 = minimal palisade ring + few tents, not a Keep. Add ShowCamp to the caller touch-points.
- **M2 faction recolor/transparency:** one opaque mesh can't partial-recolor or do alpha. Put **banners/trim in a tiny SEPARATE submesh+material** (transparent, MaterialPropertyBlock `_Color` per owner) → +1 draw call, enables faction tint + the shadow disc without rebuild. mesh.colors (single Color32 channel) is consumed by per-house tint baking — do NOT also try to use it for faction mask.
- **M3 cache vs variety:** choose **per-hex UNIQUE meshes** (seed=Index drives variety as designed; no cross-hex (tree,tier) mesh cache). Accept the memory cost at prototype scale; revisit GPU instancing / LOD impostors for MMO scale later (P-future). Remove the "cache keyed (tree,tier)" claim.
- **M4 flat-unlit blockiness:** unlit shader ignores normals → multiply each vertex's baked color by a **face-direction shade factor at AddBox time** (top brightest ~1.0, +X/+Z sides ~0.85, −X/−Z sides ~0.7) = free fake-AO/directional shading. Essential for the "dense + detailed, NOT blocky" mandate.
- **Shader fix:** UnlitTexVertexColor frag = `tex2D(_MainTex,uv) * i.color * _Color` — KEEP `_Color` (needed for MPB faction tint on the banner submesh).
- **m1 scale:** unify BuildCastleVisual 1.05 → **1.1** (match SpawnWholeHexVisual).
- **m2 coords (harmless but correct it):** SlotLocalPos returns WORLD offset BigRadius*0.56=1.4WU; inside parent scaled BigRadius*1.1 that is local 0.509 (not 0.56), and true local SubHexRadius=0.2545 (not 0.28). The settlement mesh is self-contained so the normalized 0.56/0.28 values are internally consistent and FINE to use — just don't claim they "match SlotLocalPos." Districts that used SlotLocalPos are being deleted.
- **m5 note:** `Mat()` uses `Unlit/Color` (flat, untextured) — textured prims need the new MakeTexMat-style path; MakeTexMat is in HexTile.cs:950 (move/replicate into BuildingTex).
- **m8/m9 SEQUENCING (important):** the Town/Keep/Capital tree + tier(1-5) DATA MODEL does not exist yet (BuildingType only has Town/City/Castle; HexTile.WholeHexBuilding is single enum, no tier/tree). **Build the settlement data model on HexTile FIRST** (SettleKind + tier fields), THEN repoint art callers. Delete BuildSlotMarker ghost (BuildSlotMarker.cs:82 calls BuildMesh) with the Develop flow.

## Impl order
1. BuildingTex atlas + UnlitTexVertexColor.shader.
2. MeshBuilder + Dome/Prism8 templates + reimplement Prim/PrimRot + CombineToSingleMesh.
3. House + HouseCluster (prove density/variation on one tier).
4. CurtainWall/Tower/Gatehouse/Donjon.
5. Palace/CivicLandmark + props.
6. BuildSettlement + §2 table; repoint HexTile callers; delete old builders.
Files: Assets/Scripts/BuildingArt.cs, Assets/Scripts/HexTile.cs (callers ~481–505 & ~619–645), new Assets/Scripts/BuildingTex.cs, new Assets/Shaders/UnlitTexVertexColor.shader (clone UnlitTintedTexture).
