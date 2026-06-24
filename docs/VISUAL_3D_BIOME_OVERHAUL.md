# 3D Biome/Terrain Overhaul Plan (design agent, 2026-06-24) — for lit 3D pixel-art

ORGANIZING PRINCIPLE: In flat-P2, VALUE (brightness) carried elevation + ownership + AO, all baked. Under a real sun, value belongs to the LIGHT. So every job value did must move to a channel the sun doesn't touch: **elevation→real GEOMETRY, ownership→hue/rim/desaturation, AO→mesh NORMALS.**

## KEEP / REBUILD / DELETE
- **KEEP 100% (it's data, renderer-agnostic):** ALL of HexGrid generation — biome classification, rank-normalize, mountain ridge-walk, oasis, shores, lakes, connectivity, territory grouping, resource table. Plus BiomeColor palette, HexSeed/variant scheme, the lit toon shader skeleton, the overlay-line ownership/selection system (re-anchor Y only), the deterministic LCG texture generators (strip shading, keep structure).
- **DELETE (conflict w/ light):** BandTint ELEVATION banding 0.80/1.00/1.20 (double-darkens: ×0.80 band × ×0.82 toon shadow = ×0.66; ×1.20 clips white) → _Color goes white; BandTint OWNERSHIP dim ×0.66/warm ×1.06 (stacks→mud/clips); Brighten per-hex jitter 0.97-1.03 (quilt under uniform light).
- **REBUILD:** flat hex tops (identical N·L → no form) → stepped/beveled/domed/jagged tops; baked fake-AO in textures (Canopy NW ramp, MakeMountain diag facets, Blob3 shading) → flat albedo, keep pattern/hue only; unlit two-tone cliffs (HexTile + TerritoryGroup) → LIT sides w/ real normals + biome cross-section; radial ForTransition → per-edge rim wedges; ownership material-cache split → collapses to (biome,variant,snow) once ownership leaves _Color; water → lit PixelWater.

## ELEVATION AS GEOMETRY (gameplay stays flat — Y is purely visual; pathfinding is graph-based via Neighbors, ZERO change)
Quantized STEPPED PLATEAUS (clean cliffs + flat-enough tops for cities), STEP=0.7wu. baseTopY = FACE_Y + ElevBand*STEP (0.05/0.75/1.45). mountainTopY = FACE_Y + 2*STEP + (0.9+1.3*Clamp01(MountainHeight-0.8))*STEP (~2-3wu tall). Land tops: BuildBeveledTop (1-2 texel inset ring dropped ~0.06 → rim highlight + silhouette = biggest "3D" tell). Hills: BuildDomedTop (raise center vertex +0.25 → lit dome). Mountains: BuildMountainCap (jagged low-poly cone, ring verts to randomized heights seeded by HexSeed, RecalculateNormals → facets; Snow flag caps top ring white). Cliffs = real height delta to lower neighbor, lit.
TOUCHES: split BuildFanMesh→3 builders; SetBiome computes baseTopY+builds top+extrudes sides to neighbor band; SetMountain swaps 0.30*height for mountainTopY; OnJoinGroup formula; BuildHitSlab yTop→baseTopY+0.15 (else clicks miss raised tiles); **RE-ANCHOR EVERY OVERLAY Y** (selection/owner-rim/group-sep/hover/ownership-border/dashed — all hardcoded Y literals) via a new HexTile.TopY accessor — BIGGEST migration cost. Settlements parent to tile so ride up automatically (verify FX/banner). Camera: keep STEP modest so map isn't a wall; height static→no new shimmer.

## TEXTURES = PURE ALBEDO (ultra-high-res)
SZ 48→192 (256 if mem allows), Point+mipChain (Bake already correct). STRIP all directional/AO gradients (Canopy litAmt, MakeMountain diag, Blob3-as-light) + Brighten jitter. Albedo = flat LOCAL color/material detail only (grass blades, dirt flecks, pebbles, sand grain, lichen) — high-freq crisp texels, tileable. NO baked highlight/shadow/elevation/occlusion. Keep 4 variants (differ by PATTERN not value) + BiomeColor hue ladder. Texel density = internalHeight/(2*orthoSize); tiling 1× (already). Shader retune: _Color now white → add COLORED AMBIENT FLOOR (~0.40 warm) so 0.82 shadow band doesn't crush; ramp ~0.78/0.90/1.0 + floor. Then 1px outline pass.

## BIOME IDENTITY VIA 3D ELEMENTS (Songs-of-Conquest = lit ground + billboard props)
Plains: flat bevel + sparse grass tufts 2-4/hex. Forest: flat forest-FLOOR albedo + DENSE tree billboards 6-10/hex (PPU64, normal-mapped Laigter, URP SpriteLit, blob shadow, density∝Moisture) — trees ARE the form (why Canopy baking stripped). Hills: domed top + boulder/scrub billboards 2-3. Mountain: jagged cap + scree; Snow cap albedo. Desert: flat/rolling + subtle dune crowns + cactus/rock 1-2 (ripple stays in albedo micro-relief). Tundra: flat + frost-shrub/rock 1-2. Oasis: water-disc mesh inset + palm billboards 4-6. Water: §water.
PROP PIPELINE: billboards on the unit path (DirectionalSpriteAnimator/PPU64) + SpriteLit + per-sprite normal map (sun rakes props+terrain coherently); GPU-INSTANCE per (biome,variant) + cull (draw-call budget is the risk). New HexProps component, HexSeed-seeded, density from biome+Moisture. Billboards NOT meshes (cheaper, consistent w/ units).

## CLIFFS + PER-EDGE BORDERS
Lit cliffs: quad-strip sides w/ true outward XZ normal (code already computes `norm`), LIT material (not Unlit/Color), biome CROSS-SECTION albedo = rock/earth body + thin topsoil CAP band of surface biome at top ~15% (hills=rock+scrub cap, desert=sandstone+sand cap); neighbor does NOT paint this hex's cliff; height = topY-neighborLowestTopY.
Per-edge borders: KILL radial ForTransition; for each of 6 edges w/ differing neighbor → thin LIT rim-wedge overlay mesh on THAT edge, tinted neighbor's BiomeColor, Bayer-dithered, ~7 shared materials (one/biome, no cache explosion). Desert hex shows sand→grass on grass edge AND sand→rock on hills edge simultaneously. + seam props. Data ready: ApplyTransitions(neighborBiomes) gets the per-neighbor list — feed 6-dir edge masks not the dominant.

## OWNERSHIP/SELECTION (no brightness multiply)
Delete BandTint ownership term. Player-colored RIM (keep, primary cue, re-anchor Y). Red union + dashed borders (keep, re-anchor Y). Wilderness recede = DESATURATION toward biome-grey in shader (_Saturation uniform owned=1.0/neutral~0.7 — pulls CHROMA not value, never fights sun). Selection/hover = unlit outlines (keep, re-anchor Y). Ownership = hue+rim+saturation, NEVER brightness.

## WATER (lit+animated)
New HexConquest/PixelWater: 2-3 toon depth bands (from ApplyOceanDepth gradient + lake data), slow-scrolling pixel NORMAL (moving glints) + quantized specular toward sun, Bayer foam at shores (shore types from ClassifyShores kept, restyled lit). World-space UVs (P3 audit finding) so adjacent water = continuous animated surface no per-hex seam. Oasis pool reuses at small scale.

## SEQUENCE (each shippable; A before B or geometry still double-darkens)
- **A (LOW risk): kill conflicts first** — _Color→white (remove BandTint elev+ownership), delete Brighten jitter, add colored ambient floor to shader. Instantly stops double-darkening; map looks flatter until B (expected).
- **B (HIGH risk/effort): real elevation geometry** — 3 top builders + STEP height + raise collider slab + RE-ANCHOR EVERY OVERLAY Y via TopY accessor. Biggest landmine (pervasive Y literals); test clicks on raised tiles.
- **C (Med): lit cliffs + cross-section.**
- **D (Med): albedo cleanup + ultra-high-res** (SZ 192, strip AO, texel density). Risk: texture memory.
- **E (Med): per-edge rim wedges** (replace radial transition). Cap ~7 materials.
- **F (Med): lit water** (PixelWater).
- **G (HIGH risk: draw-call budget): biome props** (tree/tuft/rock billboards, normal-mapped, GPU-instanced+culled). Biggest beauty payoff (forest).
- **H (Med): 1px outline pass + palette quantize.**
LANDMINES: overlay-Y re-anchoring (B, centralize via TopY); prop draw-calls (G, instance/cull); texture memory (D); ORDER A-before-B.
