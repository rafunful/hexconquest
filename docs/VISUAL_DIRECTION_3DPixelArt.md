# 3D Pixel-Art Visual Direction (research agent, 2026-06-24)

## PER-EDGE BIOME BORDERS (user question 2026-06-24) — P3 refinement
A hex can border a DIFFERENT biome on each of its 6 edges (e.g. desert touching grassland on one edge, hills on another). Current ForTransition does ONE radial dither toward the single dominant neighbor — wrong for mixed neighbors. Design:
- **Top-face PER-EDGE blend:** for each of the 6 edges whose neighbor biome differs, dither THAT neighbor's color into a thin band along THAT edge only — so a desert hex shows sandy→grass on its grass edge AND sandy→rock on its hills edge simultaneously. Baking every per-edge-neighbor COMBO into textures is combinatorial (explodes the cache) → instead use a thin **RIM-WEDGE overlay mesh per differing edge**, tinted to the neighbor's BiomeColor (only ~7 shared materials, one per biome). Lit + dithered so it stays 3D-pixel-art. (6-direction edge masks define each wedge.)
- **Side-wall cliffs (where elevation differs):** the exposed cliff = the HEX'S OWN biome cross-section (rock/earth) with a thin TOP-SOIL CAP band of its surface biome — the neighbor does NOT paint the cliff (it's this hex's "ground profile"). E.g. a hills hex's cliff = rock with a grass/scrub cap.
- **Organic seam props (Songs-of-Conquest style):** scatter a few transition props on the border (rocks/tufts/sand patches) so the seam reads natural, not a hard line.
- Implement after Phase 0 lighting (it's a top-face + cliff rendering refinement; depends on lit shaders + per-edge neighbor data already available via ApplyTransitions' neighborBiomes list).

## ⚠️ USER CLARIFICATION (2026-06-24): ULTRA-HIGH-RES pixel art in 3D — NOT chunky/retro
This OVERRIDES the research's 640×360 downsample recommendation. The look is **crisp, detailed, high-fidelity pixel art on lit 3D meshes at FULL native resolution** (think high-res Songs-of-Conquest, not blocky retro). Concretely:
- **NO aggressive pixelation downsample.** Render at native 1920×1080+ (RenderScale 1). Do NOT render to 640×360. The "pixel-art" identity comes from **high-res, point-filtered, hand-detailed pixel-art TEXTURES** (crisp square texels, many of them per hex) + crisp edges — NOT from downsampling the whole frame.
- **Bump texture resolution UP** for ultra-high-res detail: biome textures 48px → **128–256px**, settlement/roof/wall detail textures higher too, all `FilterMode.Point` so texels stay crisp at the higher density. More fine pixel detail = "ultra high res."
- **Keep:** real directional light + 3-band quantized toon ramp + mesh normals (the 3D FORM), warm ambient floor, biome palettes + Bayer dither. These give 3D form while staying pixel-art.
- **Outline:** optional, THIN (1px at NATIVE res, not internal-res), darkened-albedo multiply — or omit if it reads too cartoon. Test both.
- **Texel density:** target ~1:1 (or finer) crisp texels at the gameplay zoom with HIGH texel count; camera texel-snap (round pan to the texel grid) + size-quantize to kill shimmer, tuned to the high-res grid (not a chunky grid).
- **Pixelation post becomes:** at most a light palette/quantization + thin outline at native res — NOT a resolution reducer. If any "pixel snapping" is used it must preserve the high-res crispness.
- Net: Phase 0 = lighting + normals + lit URP shaders (3D form) + HIGHER-RES crisp pixel-art textures. Phases 1-3 as below MINUS the chunky downsample.



## ✅ PHASE 0 DONE + LIVE-VERIFIED (2026-06-24) — lit 3D foundation
User chose to switch to the 3D Forward renderer. Implemented + verified live:
- Created Assets/Settings/ForwardRenderer.asset (UniversalRendererData) + repointed UniversalRP m_RendererDataList[0] to it (was Renderer2D) via Assets/Editor/SwitchToForwardRenderer.cs (-executeMethod, idempotent).
- Rewrote both shaders to URP-HLSL LIT TOON (same names/_MainTex/_Color → drop-in): gentle 3-band N·L ramp (0.82/0.91/1.0) so vivid palette stays bright + gains form. MeshBuilder.Build now RecalculateNormals (settlements lit). Scene already had a directional Sun (GameManager.SetupLighting) now actually used.
- LIVE RESULT: 0 shader/render errors; terrain renders LIT + dimensional (biome variety + relief reads), capital settlement = proper 3D lit stone fortress, owner-rim clear, UI/HUD/scroll/action-bar/water all render, start-flow + camera-focus still work. Renderer switch did NOT break UI.
- FLAG: a white blank billboard where an army sprite should be — sprite assets exist (Resources/Sprites/Hero,Skeleton) + default Sprites material is renderer-agnostic, so likely PRE-EXISTING placeholder art, not a switch regression. Verify in a later unit pass.
- The lit look is intentionally GENTLE now; the big "3D pixel-art pop" comes NEXT: (1) 1px depth/normals OUTLINE pass (now possible on Forward renderer — needs URP Depth+DepthNormals enabled), (2) hex bevel rims, (3) stronger settlement normals, (4) ULTRA-HIGH-RES textures (bump 48→128-256px). Revert = SwitchToForwardRenderer points back to Renderer2D + unlit shaders.

## ⛔ PHASE 0 BLOCKER FOUND (2026-06-24): project uses the URP **2D Renderer**
UniversalRP.asset m_RendererDataList → Renderer2D.asset (guid 424799608...). Under the 2D Renderer, `GetMainLight()` returns no 3D directional light → the lit toon shaders render uniformly dark (just the shadow floor, no form). Verified live: lit shaders → near-black map. Shaders REVERTED to unlit (working P2 look restored). Runtime-lit 3D + depth/normals outline both need a 3D renderer. FORK (user decision):
- **A: switch URP to a 3D Forward (UniversalRenderer).** Unlocks real lighting (lit toon shaders work) + depth/normals outline pass. Correct for SoC-grade dynamic-lit 3D pixel art. RISK: Light2D ("Global Light 2D") becomes inert; SpriteRenderer units render unlit (fine — they were effectively unlit); must verify sprites/UI still render; create UniversalRendererData + repoint URP asset. Bigger change.
- **B: stay on 2D Renderer, BAKE directional shading into mesh vertex colors at build (CPU).** Renderer-agnostic, zero risk to sprites/UI/2D-lights. Form from baked normal·sun per-vertex (settlements already do this for fake-AO; extend to terrain cliffs/relief). Fixed sun + fixed camera → baked looks identical to dynamic for static geometry. Downside: flat hex tops stay uniform (fine — flat ground); harder to do the full-screen outline pass cleanly.

## ENGINE CORRECTION (verified): project is URP, NOT Built-in RP
GraphicsSettings.asset → Assets/Settings/UniversalRP.asset (Linear, HDR on, RenderScale 1, Upscaling Auto, no renderer features yet). Current shaders (UnlitTintedTexture, UnlitTexVertexColor) are CGPROGRAM/UnityCG (built-in style) — they RENDER under URP but are SRP-batcher-incompatible + UNLIT. Pixelation/outline post = ScriptableRendererFeature + ScriptableRenderPass (or stock Full Screen Pass Renderer Feature), NOT OnRenderImage/Blit. Real lighting = 1 directional light + URP-HLSL lit shader.

## DIAGNOSIS: why it reads flat
Game is ALREADY a hybrid, just not lit/unified: 3D hex+settlement meshes carry FLAT UNLIT pixel albedo (no light, no normals), next to 2D billboard sprite units (DirectionalSpriteAnimator, PPU 64 — already HD-2D-style). Nothing casts/receives light, nothing shares a pixel grid → flat.

## CHOSEN APPROACH: Lit low-poly meshes + pixel-art albedo + global low-res pixelation/outline post (keep billboard sprite units) = Songs of Conquest model
Reuses 100% of P1/P2 (48px biome textures→albedo, MeshBuilder settlements→lit, sprite units stay). Adds form via lighting+normals; adds pixel-art identity via ONE post-pass unifying meshes+sprites on a single pixel grid. (Voxel/HD-2D-billboard-terrain rejected — would discard the 3D hex meshes which ARE the structural strength.)

## PER-CATEGORY
(a) **Terrain/biomes:** light it — new `HexConquest/PixelLitTerrain` URP-HLSL: albedo=tex*_Color × 2-3 band quantized N·L ramp + COLORED ambient floor (~0.35-0.45, shadows tinted never black so vivid palette survives; _Color still does elevation band + ownership dim). RecalculateNormals on hex tops AND cliff/territory side-walls (side-walls catching different N·L = elevation finally reads as height). CHUNKY BEVEL RING (~1-2 internal-px) around hex top edge → clean 1-px outline lip + rim highlight (biggest "it's 3D" tell). Bayer-dither toon band seams on slopes (reuse Bayer4). Lock texel density (§4).
(b) **Trees/props:** BILLBOARD pixel sprites (same path as units, PPU 64) NOT meshes — dense+cheap+consistent. Normal map per sprite (Laigter/SpriteIlluminator auto-gen) via URP SpriteLit so sun rakes trees+terrain together + blob/2D-shadow.
(c) **Settlements:** MeshBuilder already bakes face-dir fake-AO into vertex colors (upper-left sun) — feed `PixelLitVertexColor` (lit clone: albedo=tex*vColor*_Color × N·L ramp) so baked AO becomes occlusion UNDER real sun. RecalculateNormals/author normals in MeshBuilder. Outline = clean 1-px silhouette per house. Keep faction banner MPB tint.
(d) **Units:** already correct billboards — just switch material to URP SpriteLit + per-frame normal map so sun rakes them (HD-2D). Pivot/PPU stay. Inherit global pixelation → same grid = coherence.
(e) **Water:** replace flat Unlit/Color with `HexConquest/PixelWater`: 2-3 toon depth bands + slow scrolling pixel normal (animated facets) + Bayer-dithered foam at shores + quantized specular glint toward sun, lit. Biggest single upgrade. (Supersedes the P3 mainTextureOffset water plan — but P3 audit's WORLD-SPACE-UV + lake-gradient findings still apply.)

## RENDERING RECIPE (1920×1080 target)
- **Internal res / pixelation:** 640×360 default (×3 → 1080, point-perfect, no shimmer); 480×270 (×4 chunkier) toggle; 320×180 (×6) extreme. Apply via either (1) QUICK: URP RenderScale=0.3333 + Upscaling Filter=Point (one toggle, zero code — use to validate), or (2) ROBUST: ScriptableRendererFeature → explicit 640×360 RT (point) → outline+quantize → point-upscale blit (exact grid/order control; stock Full Screen Pass Renderer Feature can host the material).
- **Lighting:** 1 directional sun upper-left (matches baked conventions: Canopy lights NW, SH_PX>SH_NX, roofs ~1.0). Shading: finalRGB = albedo*(ambient + rampedNdotL), N·L QUANTIZED to 3 hard steps (dithered seams). Warm ambient floor 0.35-0.45 (saturated biomes never crush black). MSAA OFF (fights crisp pixels; point-upscale does edges).
- **Outline:** YES thin — 1-px Sobel/Roberts on DEPTH+world-NORMALS at internal 640×360 res → exactly 1px everywhere (the core "reads as pixel art" trick). Color = darkened MULTIPLY of underlying albedo (ink, not black cartoon stroke). Requires URP Depth Texture + Depth-Normals prepass enabled.
- **Palette/dither:** keep baked per-biome palettes + Bayer4. Optional final palette-quantization (snap N levels/channel or LUT) in post material to unify sprites+meshes into one palette.
- **Camera texel rules (make-or-break for stable square pixels):** texel density = internalHeight/(2*orthoSize) px/unit. Pick canonical gameplay zoom, set terrain UV tiling so 48px biome tex ≈ that many internal px/hex (~1 texel:1 px). With sprites fixed PPU 64, scale terrain tiling to match px/unit. SUB-PIXEL JITTER is the classic bug (shimmer on pan/zoom): SNAP camera pos to internal-res texel grid every frame (round pan to 1/pxPerUnit) + QUANTIZE orthographicSize to discrete steps (not continuous zoom); optional sub-pixel UV offset on final blit for smooth pan. 45° yaw fine.

## ENGINE CHANGES (layer onto P1/P2, discard nothing)
Shaders (URP HLSL): 1. PixelLitTerrain (drop-in for UnlitTintedTexture — same _MainTex/_Color so HexTile/HexGrid assignment unchanged); 2. PixelLitVertexColor (drop-in for UnlitTexVertexColor, settlements); 3. PixelWater; 4. PixelPost (outline Sobel on depth+normals + optional palette quantize, run by feature at 640×360).
Pipeline: new PixelArtRendererFeature:ScriptableRendererFeature (render 640×360→outline/quantize→point blit) OR RenderScale 0.3333+Point quick win. URP asset: enable Depth Texture (+Depth-Normals), MSAA off. Add directional Light in GameManager scene setup (~GameManager SetupCamera/SetupLighting — note SetupLighting ALREADY adds a sun + ambient; the gap is the UNLIT shaders ignore it). RecalculateNormals hex tops+cliffs (HexGrid/TerritoryGroup), author normals in MeshBuilder (settlements), add hex bevel ring. Camera texel-snap+size-quantize in CameraController. Units/trees → URP SpriteLit + normal maps.

## PHASED ADOPTION (visual-jump-per-effort)
- **Phase 0 (biggest jump, 1 pass):** directional sun + swap terrain & settlement shaders to PixelLit toon-ramp + RecalculateNormals, THEN pixelation+outline post (start RenderScale 0.3333+Point to validate cheaply). Result: lit form on every mesh + unified pixel grid + 1-px silhouettes. RISK: CG→URP-HLSL port; sub-pixel jitter (mitigate w/ camera-snap immediately). This phase alone resolves the complaint.
- **Phase 1:** PixelWater + hex bevel ring + cliff normals. Low risk, big gain.
- **Phase 2:** tree/grass/prop billboard sprites + normal maps + blob shadows; units→SpriteLit. Risk: asset authoring + draw-call budget (GPU instancing).
- **Phase 3:** promote RenderScale→full ScriptableRendererFeature; palette-LUT quantize; bloom + DoF/tilt-shift at close zoom (Octopath diorama); contact AO. Tuning, not technical risk.

## KEY REFERENCES
unity-isometric-pixel-pipeline (closest, Unity6 URP, 640×360+toon+1px outline+sharp upscale): github.com/bababuyyy/unity-isometric-pixel-pipeline. Songs of Conquest (sprites-on-lit-3D): steamcommunity.com/app/867210 + wikipedia. HD-2D: wikipedia/HD-2D + unrealengine Octopath spotlight. URP pixelation: github.com/whateep/unity-simple-URP-pixelation, kyriota.com/2022/08/02. Sub-pixel jitter/camera-snap: davidhol.land/articles/3d-pixel-art-rendering. URP outline: cyanilux custom-renderer-features, ameye.dev edge-detection, roystan outline. Sprite normal maps: laigter (azagaya.itch.io), codeandweb SpriteIlluminator.

BOTTOM LINE: one directional light + two URP-HLSL toon shaders + a 640×360 point-upscale + 1px outline pass + mesh normals + camera texel-snap = coherent Songs-of-Conquest-grade 3D pixel-art, discarding NO biome texture/mesh/sprite already built.
