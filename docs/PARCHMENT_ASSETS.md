# Parchment UI assets (SpriteCook, generated 2026-06-28b)

Staged at `Assets/Resources/Parchment/*.png` (HD, transparent where noted). Generated for the HYBRID
parchment UX pass (TODO #3). SpriteCook asset IDs (recover via `list_recent_assets` if URLs expire):

| File (Resources/Parchment/) | SpriteCook asset_id | Size | Use | 9-slice? |
|---|---|---|---|---|
| `parchment_grain.png` | `407eec2d-2dfc-42c6-8b97-9e077480ceec` | 1024² (JPEG, no alpha) | tinted panel background (Tiled or stretched, multiply the palette over it) | tile/stretch |
| `frame_ornate.png` | `27e5d73a-58cd-40c0-bf8f-3a1cd415e8e8` | 1024² RGBA, transparent center | hero-panel border (army menu / research / capital). Walnut + gold filigree corners | YES — set border ~140px (clears corner ornament); straight edges are plain wood |
| `header_banner.png` | `656f8ecc-3120-41bc-9c51-976f08d08311` | 1376×768 RGBA | panel TITLE bar overlay. Torn scroll w/ rolled ends → NOT tileable; place at fixed width centered | NO (fixed) |
| `wax_seal.png` | `51d44bb8-9e8e-4908-a8a5-a5d6aaacfeb5` | 698² RGBA | army-accent token / TRAIN/confirm stamp. Heraldic crest, deep crimson | NO |
| `corner_ornament.png` | `059ac6d5-baf2-4129-9c01-bca6ddf4c2f9` | 918² RGBA | came back as a 4-CORNER filigree set (TL/TR/BL/BR). Cut into corner ornaments for panels/tabs | NO (cut quadrants) |

## Loading approach (runtime 9-slice, avoids import-setting weeds)
Load as Texture2D and build sprites in code with the `Sprite.Create(tex, rect, pivot, ppu, 0,
SpriteMeshType.FullRect, border)` border overload → `Image.type = Sliced; fillCenter = true`. This
sidesteps per-asset TextureImporter border config. Requires the texture importer to expose the bytes:
either set the importer to a readable Default texture, or load the PNG bytes and `LoadImage` into a
`Texture2D`. Phase-B builder to pick the cleanest path and verify in the running editor.

## Palette (from research) — apply by tinting the grain + ink text
- Parchment fill: `#E8D9B5` / `#D9C7A0` / edge `#C9B381`  · inset/trough `#B89F73`→`#9C8557`
- Ink: primary `#2A2118` · body `#3E3327` · secondary/disabled `#6B5C45`
- Frame keyline `#3D2E18` walnut `#5A4326` · wax red `#8C2F22`/`#A83B2C` · gilt `#B8860B`/`#D4A437`
- Positive (Train/Build) forest `#4E6B33`/`#5E7D3E` · highlight glow `#E8C56A` low-alpha
- Army accents: keep the 5 hues, desaturate ~20% + darken → heraldic tints (ribbons/seals, not fills)

## Fonts (OFL, drop .ttf into Assets/Fonts/, load as dynamic Font)
- Titles ≥20px: **Cinzel** (or IM Fell English). Body ≤16px: **EB Garamond**. Keep ornate serifs OFF
  small text (muddy <16px). Replace white text Outline with faint sepia `#3D2E18` low-alpha shadow.
</content>
