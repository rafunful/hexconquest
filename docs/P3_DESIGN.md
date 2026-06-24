# P3 Visual Style + Water Animation Design (agent output, 2026-06-24) — pre-audit

Scope: water wave+shoreline animation (headline), lake gradient, ambient props, transition/relief polish, style coherence. P2 already shipped full-color biome textures/palette/mipmaps/M2 cache/relief/cliffs/owner-at-zoom. P3 only touches the WATER texture family + adds props/animation.

KEY PREREQUISITE: water materials currently NOT shared — ApplyOceanDepth (HexTile:376), SetLakeBodyStyle (:299), SetShore (:487) each MakeTexMat→new Material/tile (no batching, ~1000+ instances). Must route water through a banded shared-material cache (mirror M2 s_biomeMats), THEN animate shared materials. This also FIXES a latent perf bug (collapses to ≤30 shared materials).

## 1. Water wave+shoreline animation
1a. Full-color toroidally-tileable wave-band textures replace grayscale MakeOceanGray/MakeLakeGray (HexTileArt:412/403) + new MakeRiver. Bake 48×48 RGB24 Point+mipChain+Repeat. MUST tile BOTH axes (ocean scrolls diagonal) → wave periods k=2π·N/48 (N int) so sin wraps exactly. Ocean: deep #13346B/mid #23589E/crest #3E78B4 + 2 bands (·3/48, ·5/48) + sparse foam #CFE6F2 at crests>0.92, keep DARK (below terrain in value ladder). Lake: calmer single band ·2/48, #2E6FB0, no foam. River: directional streaks along +u ·4/48, #2A5FA0. Cache _cOcean/_cLake/_cRiver[4] (variant=HexSeed&3).
1b. Shared banded cache: `Dictionary<(TerritoryType,int band),Material> s_waterMats` + `List<WaterAnimator.Entry> s_waterAnimList`. Helper `WaterMat(type,band,tex,tint,scrollUVs,foamPulse)` caches + registers Entry. Refactor: ApplyOceanDepth→quantize t into 6 bands, WaterMat(Ocean,band,...); SetLakeBodyStyle→§2; SetType water cases route through WaterMat. Scroll: OCEAN(0.021,0.021) diagSE |0.03|; LAKE(0.007,0.007) |0.01|; RIVER along flow |0.02|.
1c. WaterAnimator MonoBehaviour (created HexGrid.Awake after ClassifyShores): owns only the registry; Update: mat.mainTextureOffset = Repeat(scroll*t,1); if foamPulse mat.color=baseTint*(1+0.06*sin(t*4.4)). ~≤30 materials, <0.05ms/frame, batching preserved.
1d. Shoreline FOAM: SetShore→shared cache (shoreType,variant), foamPulse=true, SHORE_FOAM_SCROLL(0.05,0) u-axis lapping + ±6% pulse ~0.7Hz. CAVEAT: foam band baked at fixed +Y rows but each shore hex's water side varies — use HexSeed%4·90° UV flip to face dominant ocean edge (or accept horizontal scroll; document).
1e. OPTIONAL _ScrollSpeed shader ext (RECOMMENDED primary, additive default-0 so terrain unaffected): edit UnlitTintedTexture.shader ONLY — add _ScrollSpeed/_ScrollSpeed2 (Vector)/_Parallax2 (Range 0,1 default 0); vert o.uv=TRANSFORM_TEX+_ScrollSpeed.xy*_Time.y, o.uv2=v.uv*1.7+_ScrollSpeed2*_Time.y; frag c=tex(uv); c=lerp(c,tex(uv2),_Parallax2*0.5); return c*_Color. Animator sets props ONCE (zero per-frame CPU, GPU drives via _Time.y). Fallback = mainTextureOffset MonoBehaviour path (1c). Same Entry registry, switch by bool useShaderScroll. Determinism: motion = _Time only, cosmetic, gameplay never reads.

## 2. Lake center-shore gradient (P2 UX: lakes flat cyan)
LakeBody.Init (LakeBody.cs:25): compute centroid + per-member dist/maxDist → HexTile.ApplyLakeDepth(t). ApplyLakeDepth: quantize t ~4 bands, WaterMat(Lake,100+band,...), DARKER center #1C4E86 → lighter rim #3A74B0. SetLakeBodyStyle keeps seamless border recolor but stops per-tile face material. Order: Init→SetLakeBodyStyle→ApplyLakeDepth. Animates at lake speed free.

## 3. Ambient props (P2 §6, deferred)
New AmbientProps static, HexGrid.Awake after FormTerritoryGroups, iterate _territories. Skip Type!=Land / IsMountain / HasSettlement / HasCastle. Gate (HexSeed%10)<3 (~30%). Count 1+((HexSeed>>2)&1) cap 2. Slots ring 1..6 via SlotWorldPos, NEVER slot 0. Height≤0.15 desaturated. Biome→prop: Forest conifer #2E4A2A; Hills boulder #8C8066; Plains tuft #6E8C46/flower #D8C24A; Desert cactus #5E7E48; Tundra shrub #5C6A58; Oasis palm #1C5C2E; Mountain none. Render: GPU-instanced shared material/type (enableInstancing) OR Graphics.DrawMeshInstanced (preferred, no GO/Update). NO collider + IgnoreRaycast layer (never intercept clicks). Cap MAX_PROPS=800 (~680 expected @50×50). Built once, no animation.

## 4. Transition/relief polish
ForTransition (HexTileArt:126): add MID-TONE step — A→Lerp(A,B,0.5) inner band (rad 0.45-0.72) →B outer (0.72-1.0), each Bayer-dithered (2 soft steps smoother than 1 hard boundary, same cache key). Relief BandTint already {0.80,1.00,1.20} + jitter 0.97-1.03 — verify reads, no change. ANISO: Bake() set tex.anisoLevel=3 (cheap big win at grazing iso angle, keeps distant terrain crisp). Optionally widen land↔water shore dither.

## 5. Style coherence checklist
Light dir lock NW(-1,0,-1) everywhere (side extrusion + Canopy already; audit BuildingArt fake-AO to match; wave crest-light bias NW). Value ladder darkest→brightest: deep water < shadowed cliffs < forest < terrain mid < shore sand < settlement walls/roofs < foam/snow/selection-yellow. Saturation: wilderness desat, jewels=oasis+settlements, water mid, foam/snow near-white accents. Accent hues (player-yellow rim/selection/owner) reserved off terrain palette. Ocean border mesh Unlit/Color (won't animate) — match tint to darkest depth band so seam doesn't flicker.

## 6. Perf+integration
WaterAnimator never touches M2/tiles — reads only s_waterAnimList (separate s_waterMats cache). Tint in material.color, motion in mainTextureOffset/_ScrollSpeed — independent channels; foam pulse multiplies stored baseTint (no drift). Banding collapses ~1000+ water materials → ≤30 shared static-batchable (NET WIN). ≤30 mat Update trivial; props built-once instanced no Update; +~12 water tex @6.9KB <0.1MB; shader path zero per-frame CPU. Build order: WaterAnimator after ClassifyShores; AmbientProps.Build after FormTerritoryGroups.

## AUDIT RESOLUTIONS (folded 2026-06-24 — apply when P3 implements; P3 ON HOLD pending 3D-pixel-art direction)
Audit VERIFIED: BuildFanMesh UV is AFFINE/planar (not radial) so uniform offset scroll reads as clean directional motion (headline technique sound); props can't intercept clicks (RaycastAll default mask excludes IgnoreRaycast + classify only acts on HexTile/banner/army); land/M2/ownership isolated from water refactor; LakeBody.Init + HexGrid insertion points valid; scroll wiring correct.
- **LEAD (make-or-break):** water faces use LOCAL poly UVs normalized per-tile → every water hex has IDENTICAL UVs → on a SHARED material = synchronized lockstep "moving wallpaper" + crest discontinuity at every ocean edge (ocean tiles never merged). FIX: give water faces WORLD-SPACE UVs (uv = worldPos.xz / period) via a water variant of BuildFanMesh → whole ocean = one continuous scrolling sheet, no phase-lock/seam. Without this the headline animation fails.
- **B1:** cache key (TerritoryType,int) can't carry variant/shoreType → collisions. Use composite-int vKey like s_biomeMats (band + variant*K + shore*K2 + lake*offset).
- **B2:** s_waterAnimList is append-only + statics never cleared across world reloads → leak/compounding writes. Clear registry at world-gen start (or register idempotently keyed by material); ensure single WaterAnimator (parent under grid / destroy old).
- **M1:** full-color water tex + depth-tint = double-darkening. Pick ONE: (a) full-color tex + near-white band tint (loses hue range, gains batch) OR (b) grayscale water + colored band tint (keeps hue). Don't do both.
- **M2:** 6 ocean bands = visible stair-stepping; use 12-16 bands (+ optional boundary dither).
- **M3:** lake border-mesh stays flat light while face center darkens → grout reappears. Band the border mesh WITH the face (or set border to darkest band).
- **m1:** gate the parallax 2nd tex2D behind `#pragma shader_feature _SCROLL` so terrain keeps single-sample (not unconditional). m2: foamPulse reads STORED baseTint + OFF for depth-band ocean (else gradient flickers). m3: anisoLevel near-inert under Point filter (skip/low-pri). m4: world-UV water needs tiling baked into UVs, leave _MainTex_ST default.

## File hooks
HexTileArt: MakeOcean/Lake/River(v) tileable (periods 2π·N/48) + _cOcean/_cLake/_cRiver[4] + Ocean(v)/Lake(v)/River(v); soften ForTransition mid-step (~139); anisoLevel=3 in Bake (518).
HexTile: s_waterMats + s_waterAnimList + WaterMat() + WaterAnimEntries(); refactor ApplyOceanDepth (376, 6 bands), SetLakeBodyStyle/new ApplyLakeDepth (299), SetShore (487 shared+foamPulse), SetType water cases (343-368).
New WaterAnimator.cs (registry Update, offset or _ScrollSpeed, foam pulse).
New AmbientProps.cs (seeded capped instanced colliderless).
LakeBody.cs Init (25) per-member depth → ApplyLakeDepth.
HexGrid.cs create WaterAnimator + AmbientProps.Build after pipeline (~121/124); optional river-flow vector (toward lowest water neighbor, 6 buckets, fallback SE).
UnlitTintedTexture.shader: _ScrollSpeed/_ScrollSpeed2/_Parallax2 default 0 (terrain unaffected; vertex-color settlement shader untouched).
