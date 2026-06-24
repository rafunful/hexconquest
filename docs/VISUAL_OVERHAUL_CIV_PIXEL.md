# Visual Overhaul — Civ-VII-style terrain in high-res pixel art (DIRECTION, locked 2026-06-24)

⭐ User-chosen direction. SUPERSEDES the prior "Songs of Conquest ultra-high-res 3D pixel art"
visual direction (VISUAL_DIRECTION_3DPixelArt.md) where they conflict. **Scheduled AFTER R4**
(finish the core game loop first — user decision). Captured now so it's a fixed plan, not reinvented.

## TARGET
- Stay **3D + hex-based** (keep the engine, hex grid, large-hex/7-inner-plot model).
- **Terrain, biomes, elevation read like Civ VII** (the latest Civ): grounded/natural terrain,
  layered elevation (flat / hills / mountains), natural coastlines & rivers, terrain features
  (forest/jungle/marsh/desert/tundra/snow), readable from the strategic camera — BUT rendered as
  **HIGH-RES PIXEL ART** (not Civ's smooth shading). Pixel-art tiles on 3D relief.
- **Unit movement like Civ:** units visibly **walk along their path** with a directional **walking
  animation**, and **interact with terrain while moving** (follow elevation/hug the ground, react to
  terrain). Replaces the current sprite-slide.

## DECISIONS (user, 2026-06-24)
- **Reference = Civ VII** (grounded/natural terrain look), pixel-arted.
- **Asset pipeline = AI-GENERATED (SpriteCook) ALLOWED** — generate high-res pixel-art tilesets,
  terrain textures, biome/elevation art, and unit sprite-sheets + walk animations; import into Unity.
  (This LIFTS the previous procedural-only / no-SpriteCook constraint.)
- **Units = BILLBOARD SPRITES + directional walk animation** (classic pixel-art; camera-facing),
  moving Civ-style along the path. NOT full 3D unit models.
- **Sequence = AFTER R4** (core loop: recruitment/combat/upkeep/heal). Do not start until R4 done.

## SCOPE (to design properly when we reach it — NEW design space, so research+design first)
- Terrain rendering: Civ-VII-like biome/elevation tileset as pixel-art on the existing 3D hex relief
  (tilesets via SpriteCook generate_tileset; autotile edges/transitions; cliffs/coast/river art).
- Camera/lighting tuned for the pixel-Civ strategic look.
- Unit pipeline: SpriteCook character + generate_character_animations (walk, idle, directional);
  DirectionalSpriteAnimator already exists — extend it; CharacterMover drives walk-along-path with
  terrain-follow (sample hex elevation along the route).
- Movement feel: path preview, walk animation, terrain-height follow, arrival easing.
- Keep sim/data decoupled from rendering (existing project strength).

## NOTE
This is the visual layer; it sits ON TOP of the R0–R3 systems + R4 loop. Reuse what exists
(hex grid, biome/elevation data in HexTile, CharacterMover, DirectionalSpriteAnimator). Per the
build process: research (incl. SpriteCook capabilities + Civ VII terrain refs) → design → confirm →
build → audit → live-verify. Do NOT reinvent fixed pieces; extend them.
