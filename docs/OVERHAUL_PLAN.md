# HexConquestNika — Overhaul Plan & Decisions (persisted)

Game = Unity 6, 2.5D orthographic hex strategy (3D meshes + procedural textures, NOT 2D sprites).
Art rule: KEEP the mesh engine; push **ultra-high-res procedural pixel-art textures** everywhere possible.
Process: each phase = design agent → audit agent → implement → audit.

## Phase order (user-chosen)
- **P1 — Settlements & Capital** (FIRST). Design DONE; design-audit agent in progress; awaiting user sign-off before implementing.
- **P2 — Terrain & world-gen** (biomes, mountains, coasts). Decisions captured below.
- **P3 — Core visual style** (pixel-art textures, palette, water + shoreline animation).
- **P4 — Army visuals/anim + UI overhaul** (one consistent "old scroll/parchment" look, font, box animations).

## P1 — Settlements & Capital (design ready)
- **Districts removed entirely** (Mine/Farm/Lumberyard/Fort/Tower/MageTower/Village + the Develop zoom/placement flow). Build system = settlements only. Keep HexTile SLOT_COUNT=7 / SlotLocalPos / SubHexRadius / BigRadius as pure geometry for art layout.
- **Two buildable trees** (click owned empty hex → chooser "Small Town" | "Keep"; built on center small hex, occupies whole large hex):
  - **Town** (money + population, no upkeep): Small Town → Large Town → City → Metropolis → Megalopolis.
  - **Keep** (housing + army-capacity + UPKEEP, little money): Keep → Bastion → Stronghold → Fortress → Citadel.
- **Capital** is FOUNDED, not pre-placed. Tiers **Capital I–V**; I is wooden & ~1–3 inner hexes, grows to stone & all 7 by V.
- **New game start**: own nothing; spawn 2 small armies (3 sword + 2 archer each) on neutral land; **"Found Capital"** action builds Capital I (free, ~8s) on the active army's hex → owns that group, sets CastleTile. Harvest/Wall gated behind CapitalFounded.
- **New systems + HUD rows**: **People** (capped by total Housing), **Army cap** (base 12 + Keep/Capital ArmyCap), **Upkeep** (Keeps/Capital drain Food/Stone per 5s tick). Income tick rewritten: resource tiles + settlement income + workforce bonus → pop growth → upkeep (clamp at 0, starvation penalty).
- Each tier visual footprint grows **1→7 inner hexes** (slot fill order [0,1,4,2,5,3,6]); density rises with tier. Buildings must be DENSE + SMALL + DETAILED (not blocky): recognizable **royal palace** at capital center, packed small houses, **varied realistic roof colors** (terracotta/brown/slate/blue-grey).
- **Upgrade scroll** (parchment) on clicking a built settlement/capital: cost w/ resource icons, name, time, Upgrade button + countdown; "Max Tier" at 5. All boxes = old-scroll style.
- **Banner-when-occupied**: army on a settled/capital hex shown as a clickable banner (still movable); banner click selects army, hex/settlement click opens scroll. CharacterMover gets SetParkedOnSettlement(idx,bool).
- **Audit fixes folded in**: IsAlive guards on all army-order entry points; reset _moveArmed on army switch; dismantle camp on every relocating action; DELETE dead artifacts (VoronoiGen.cs + Voronoi HexTile.Init, BuildTentVisual, duplicate 10s OccupyTerritory, HasBuiltTower stub, stale "6-wedge" comments). Delete files: ~~HexManageController.cs~~, BuildSlotMarker.cs, VoronoiGen.cs. ⚠️ **[SUPERSEDED 2026-06-28 by P-Core R3]** HexManageController was NOT deleted — R3 **revived** it as the 787-LOC drill-in "manage plots" controller; it is now a central UI dependency, not dead. See P_CORE_BUILD_PLAN.md R3 + DECISIONS. (DRIFT-5)
- Full numeric per-tier table is in the design agent output (cost/time/footprint/income/housing/armycap/upkeep/defence per tier) — reproduce when implementing.

## ⭐ DIRECTION PIVOT (user, 2026-06-24, after 3 independent appraisals → docs/APPRAISAL_2026-06-24.md)
3 unbiased agents UNANIMOUSLY: it's a polished OPENING not a game (no opponent/win-lose, loop self-terminates, armies only shrink). User chose **PIVOT TO CORE GAME LOOP**. FREEZE further visual rebuild (biome steps C-H, settlement polish ON HOLD). Lit-3D Phase 0 + biome A+B (elevation geometry) are DONE+verified+kept as baseline (build healthy: 0 errors, real 3D relief renders).
NEXT = "P-Core: make it a game" (fun-first, MINIMAL scope, then PLAYTEST):
1. RECRUITMENT (keystone — revives ArmyCap/Housing/People/Keeps/upkeep): spend People+resources, respect ArmyCap → add units to army/garrison. UI in settlement scroll.
2. Army HEAL/reinforce at owned settlements + COMBAT PAYOUT (plunder on win).
3. Simple AI OPPONENT (needs PlayerId/faction model — none exists yet) that founds/expands/recruits/attacks.
4. WIN/LOSE condition + resource SINKS (army upkeep).
5. PLAYTEST for fun (the appraisals' #1: fun never validated).
Also flagged for opportunistic paydown: extract sim from MonoBehaviour→pure data+deterministic Tick+PlayerId+save; add economy tests; fix defence(attacker→defender); resource depletion; remove dead dup-occupy/AttackerHasVision. MMO = separate go/no-go gate, NOT a "later track."

## VISUAL: 3D-pixel-art (Songs-of-Conquest, ULTRA-HIGH-RES) — see docs/VISUAL_DIRECTION_3DPixelArt.md (ON HOLD per pivot)
PHASE 0 DONE+live-verified: switched URP to 3D Forward renderer (Assets/Settings/ForwardRenderer.asset via Assets/Editor/SwitchToForwardRenderer.cs), lit-toon URP shaders (UnlitTintedTexture + UnlitTexVertexColor, gentle 0.82-1.0 3-band ramp, drop-in same names), MeshBuilder RecalculateNormals. Terrain + settlements now LIT/dimensional; UI/sprites/water intact. NEXT visual steps: 1px depth/normals OUTLINE pass, hex bevels, ULTRA-HIGH-RES textures (48→128-256px).
SETTLEMENT DIRECTIVE (user 2026-06-24): cities/buildings must look like HIGHLY-DETAILED MINIATURE CITIES (many small packed varied buildings + streets + plaza + grand central landmark + city walls), NOT a single building. Redesign agent a9203393 reworking BuildSettlement (BuildingArt.cs) for dense miniature-city dioramas, per-tier density growth. Verify live after.
PER-EDGE BIOME BORDERS (user 2026-06-24, P3 refinement): each hex edge blends toward ITS neighbor biome (rim-wedge tinted per neighbor); cliffs show hex's own ground cross-section + topsoil cap; seam props. See VISUAL_DIRECTION doc.

## INTERACTIVE UX AUDIT CAPABILITY (set up 2026-06-24)
Can drive the LIVE game for UX audits: cliclick (mouse), screencapture (view screen, incl. `-R x,y,w,h` zoom-region to hit small UI targets precisely — full-screen downscale makes small-target clicks ±25pt imprecise), Assets/Editor/GuiPlay.Run (boots scene into GUI Play mode, no automation). Launch GUI Unity NON-batch + osascript activate Unity to bring window front (terminal covers it otherwise). Screen=1512×972 logical points. MUST close editor (pkill -9 -f hexconquestNika + rm Temp/UnityLockfile) before headless compile.

## START-FLOW UX FIXES — DONE + VALIDATED LIVE (2026-06-24)
Played the new start-flow end-to-end with real mouse, found 3 UX issues, fixed + re-validated live: (1) MODAL confirm — full-screen dim/blocker overlay behind ConfirmBox (UIManager BuildConfirmBox: _confirmBox=overlay, _confirmPanel=card; ShowConfirm sets overlay active + PopIn card) so stray map clicks no longer re-pick a site; (2) bigger Found-Capital button (220×48→300×72, font 17→22, brighter outline) lifted higher above hex (up*2.4 + screen.y+26); (3) camera glides to capital on founding (FoundCapitalCoroutine → CameraController.FocusHex(tile,18,0.7)). Compiles 0 errors; live replay confirmed all 3 + owner-rim readable at focus zoom.

## NEW DIRECTIVES (user, 2026-06-24)
1. **3D PIXEL-ART STYLE — LOCKED = "Songs of Conquest" style, ULTRA-HIGH-RES (user confirmed 2026-06-24).** Full direction in docs/VISUAL_DIRECTION_3DPixelArt.md. Key: engine is URP (not Built-in!). Approach = lit low-poly meshes + DETAILED HIGH-RES pixel-art albedo + mesh normals + 3-band toon ramp + warm ambient (3D form) + billboard sprite props/units (SoC model), reusing ALL P1/P2 work. CRITICAL USER OVERRIDE: ULTRA-HIGH-RES, NOT chunky — NO 640×360 downsample; render native 1920×1080+, bump textures 48→128-256px point-filtered, thin/native-res outline optional, camera texel-snap to kill shimmer. Phase 0 (biggest jump): directional sun + URP-HLSL lit shaders (PixelLitTerrain/PixelLitVertexColor replacing the unlit ones) + RecalculateNormals. → P3 water-anim folds into this as PixelWater. P3 design+audit banked (docs/P3_DESIGN.md).
2. **START-FLOW REDESIGN (DONE in GameManager, UIManager agent ad1fdf in progress):** no armies/capital at start → name entry → textbox "Select a hex to found your capital" → click passable hex → floating "Found Capital Here" button on hex → confirm Yes/No → FoundCapital(hex) builds capital + spawns 2 armies on ADJACENT land. Impassable/mountain/water blocked. GameManager: Start no longer spawns armies; FoundCapital(HexTile) + CanFoundCapital(HexTile) + SpawnStartingArmies + OnAwaitingCapitalSite/OnCapitalSitePicked events + OnTileClicked pre-capital branch. OLD no-arg FoundCapital()/CanFoundCapital() DELETED (UIManager agent must repoint).

## ✅ P2 COMPLETE & VERIFIED (2026-06-24)
Full pipeline done: design(terrain+visuals)→joint audit→implement(HexGrid + HexTile/HexTileArt/TerritoryGroup + GameManager/SettlementData)→compile→integration+UX audit→fold(distribution rank-norm + art palette/mipmaps/jitter/owner-at-zoom + UIManager Mine card/biome names + BuildingArt settlement↔terrain)→recompile+recapture. Final: 0 CS errors, exit 0, playmode_errors=0. Wide screenshot confirms VARIED readable biomes (dark forest / bright plains / khaki hills+desert / snow-capped MOUNTAINS / tundra / lakes), bold yellow owner rims readable at zoom, detailed biome pixel-art textures. Mine system end-to-end (foothill chooser card + stone economy). Settlement↔terrain: biome-tinted ground, hilltop terrace skirt, forest retained-trees on unfilled slots.
P3-deferred polish: water wave/shoreline animation (WaterAnimator hook designed), ambient props, lake center-shore gradient, finer transition/relief tuning.

## P2 COMPILE+RUN VERIFIED (2026-06-24)
HexGrid world-gen (Agent A) + biome rendering HexTile/HexTileArt/TerritoryGroup (Agent B) + my SettlementData/GameManager hooks: 0 CS errors, exit 0, playmode_errors=0. Wide screenshot /tmp/hexconquest_d_wide.png shows ocean-ringed continent + lakes + plains/forest texture variation + owner-rim (M6) working. SetMountain keeps Type==Land (foothill grouping OK, Agent A assumption verified).
**ISSUE for audit/tuning:** biome distribution PLAINS/FOREST-heavy — no visible desert/hills/mountains/tundra; possibly ZERO mountains (seed elev>=0.80 may rarely trigger). Tune thresholds (lower desert moisture bar, lower mountain seed uplift, widen tundra/hills bands) so all biomes appear. Verify GenerateMountains actually produces ranges.
REMAINING P2: UIManager biome hover-names + Mine chooser option; settlement↔terrain visuals (below); fold audit fixes.

## P2 INTEGRATION AUDIT findings (2026-06-24)
ROOT CAUSE: biome thresholds assume uniform[0,1] but normalized Perlin-fBm clusters ~0.5 (realized max ~0.70-0.75) → elev>=0.78/0.80 NEVER fires → ~0 Hills, 0 mountain seeds → 0 mountains → Mines impossible; ~95% Plains/Forest.
- **B1 (HexGrid ClassifyBiomes:156-167):** RANK-NORMALIZE elev+moisture (gather all land tiles' raw Fractal, map to [0,1] by rank idx/(n-1)) before classifying. Post-norm thresholds: Hills elev>=0.80; Tundra temp<=0.25; Desert temp>=0.55&&moist<0.35; Forest moist>=0.50&&temp∈[0.30,0.80]; else Plains. temp stays lat-driven (or rank-norm temp too / boost lat coeff (1-lat*1.25) to guarantee Tundra on compact continents).
- **B2 (GenerateMountains seed:464-485):** seeds need elev>=0.80 — post-B1 = top 20% so candidates exist; ALSO harden: if seedCands empty, fall back to highest-Elevation deep-interior non-protected tiles; relax MinHopsToWater>=2 on small continents. Guarantee 2-5 ranges.
- **B3 (UIManager PopulateChooser:600-611):** chooser hard-codes Town+Keep only; ADD Mine card when tile.IsMountain (else Town/Keep). AddChooserCard already routes via CanBuildSettlement/StartSettlement/EffectiveCost.
- **M1:** HexName biome-aware (UIManager:191 reads Resource only).
VERIFIED CORRECT: Mine economy (always-active bucket, BaseStone, not mis-as-capital), foothills ownable/tickable, EffectiveCost copy-safe+threaded, Awake order, EnsureMountainConnectivity guard, P1 capital no-softlock, ownership material swap batched, determinism. M2 (water/cliff materials uncached — pre-existing P1 perf, defer).

## P2 UX AUDIT findings (2026-06-24) — fold with integration audit
ART (HexTileArt/HexTile, fix regardless of distribution):
1. Palette green-on-green — Plains#6FA64C/Hills#7A9A4E/Oasis/Tundra#9AA890/Forest all in yellow-green wedge → indistinguishable at zoom. Widen hue/VALUE ladder: Plains bright warm desat lawn; Hills→khaki/olive-tan (drop green, raise red); Forest dark cooler/bluer; Tundra→grey-blue. (HexTileArt BiomeColor:105-118, MakeHills:188, MakePlains:152.)
2. MIPMAPS OFF (Bake new Texture2D(...,false) HexTileArt:509 + Point filter:510) → wide map aliases/shimmers = muddy green. Enable mipChain:true (Point base mips + trilinear minification). CHEAPEST big win.
3. Per-hex Brighten jitter 0.90-1.06 (HexTileArt:495) too wide → patchwork quilt; tighten 0.97-1.03 (variation should come from 4 pattern variants, not whole-hex value). Drop grey separator opacity ~0.20/kill in same-biome runs (HexTile:253-277); thin/darken border.
4. Owner readability collapses at wide zoom — yellow rim 0.06-wide invisible when minified (HexTile:578,590); whole map dimmed (ownK 0.62 :513) w/ no bright reference. Add zoom-scaled owner treatment / saturated owned-region overlay-glow instead of only darkening neutrals.
5. SHOULD: settlement trees render autumn-ORANGE clashing w/ green biome (BuildingArt — match canopy to biome green); edge transitions barely read (ForTransition outer 40% near-equal values :137 — widen band, soften seam); relief too subtle (3-band {0.86,1.00,1.12} swamped by jitter → use 0.80/1.00/1.20 after jitter cut); plains food cue weak; lakes flat cyan (add center-shore gradient like ApplyOceanDepth).
6. HUD legible (no action). Water anim + ambient props deferred P3.

## Settlement ↔ Terrain VISUAL interaction (user request 2026-06-24; implement in P2 integration pass / P3)
BuildSettlement should take the hex's BIOME + ELEVATION (currently kind/tier/parent/seed). SpawnSettlementVisual (HexTile) passes them.
- **Tree clearing scales with footprint:** settlement clears the inner slots it fills (1→7 by tier). Small Town (footprint 1) = clearing carved into woods, forest rings it (retain tree props in UNFILLED ring slots matched to forest). Capital V (footprint 7) = whole hex urban, no trees. Reads as "town eating into forest," soft edge not hard cut.
- **Optional gameplay hook:** building on Forest → one-time Wood refund (felled trees).
- **Hills vs Plains relief:** Plains = flat plate, level buildings. Hills (elevated, taller extrusion) = TERRACE: ground plate base Y follows hex Elevation/MountainHeight (grounded on hill, not floating/buried), stone retaining-wall skirt downhill, stepped building rows. Hilltop keep/town reinforces 2.5D.
- **Biome-tinted developed ground:** settlement ground plate tinted by biome (desert→sandy plaza, forest→cleared dirt, hills→rocky terrace) so settlement still belongs to its biome.
Implement by extending BuildingArt.BuildSettlement(kind,tier,parent,seed,biome,elevation) + retained-tree/terrace logic, and the HexTile.SpawnSettlementVisual caller — together, after Agent B's HexTile edits land (avoid mid-flight conflict).

## P2 — Terrain decisions (captured; build later)
- **Biomes decide resources** (forest→wood, hills/mountains→stone, plains→food, oasis→food, desert/tundra→little). Replaces scattered resource tiles. NOTE: balance carefully — target is a ~2000-player-per-server MMO later (see MMO note).
- **Settlement placement**: some land better/worse (desert/tundra penalized/costlier; water & impassable mountains blocked).
- **Coasts**: shore type follows neighboring biome (desert/plains→sandy, hills/mountains→rocky) WITH a probabilistic chance of exceptions (e.g. black sand by volcanic/rock, yellow sand variants).
- **Mountains (agent decision)**: range unit = **3 small-hexes wide** (1-wide reads as pebbles & breaks across hex seams; 3-wide fuses into a continuous ridge and maps to ring-slot-in + center + ring-slot-out). Placement = **noise-masked, momentum-biased ridge-walk then thicken** (seeds in high-uplift interior, gradient-aligned walks, ≤60°/step, length 4–9, ≤12% of land, 2–5 ranges, occasional foothill spur). Add HexTile.IsMountain/IsWall/Snow; a connected mountain group ≥2 large hexes → all IsWall (impassable); IsPassable becomes (Land||IsFord)&&!IsWall; only a special mountain-mine buildable on mountains. Run EnsureMountainConnectivity (open a "pass" hex if any land gets sealed) before territory grouping; protect center castle patch. Snow on tallest chain cores (height = uplift + 0.12*chainDepth, snowline ~0.82). Pathfinder unchanged (honors IsPassable). Pipeline order in HexGrid.Awake: classify → lakes → mountains → mountain-connectivity → water-connectivity → groups → resources.

## MMO note (DECIDED 2026-06-24)
User chose **"Prototype now, server later."** Build the single-player game to feel great; write all simulation logic (economy, population, upkeep, combat) as plain DATA decoupled from rendering so it lifts onto a server later with no rewrite. NO networking code yet — MMO netcode + economy-balance-at-scale is a separate future track. Per-tier numbers are tunable prototype placeholders.

## Execution cadence (DECIDED 2026-06-24)
User chose **"Run straight through P1→P4."** Implement all four phases back-to-back; stop ONLY for compile errors or genuine blockers (or a question that would materially change results).

Each phase pipeline (DECIDED 2026-06-24, expanded per user):
1. Design agent(s) → design-audit agent → fold fixes.
2. Implement → headless **compile-verify**.
3. **Integration/runtime audit agent** — does the game actually RUN, and do new systems interact correctly with everything else (economy ↔ settlements ↔ population/upkeep ↔ armies ↔ battle ↔ terrain), no broken refs / NREs / soft-locks.
4. **UI/UX audit agent** — how it reads & feels on screen: clarity, click flows, scroll/parchment consistency, hover/feedback, layout/overlap, visual coherence.
5. Fold integration + UX fixes in before starting the next phase.

## P1 design-audit findings — MUST fold in before/while implementing
BLOCKERS (won't compile / crash if ignored):
- **BuildingConstructionFX.cs** reads `WholeHexTimeRemaining`/`GetSlot().BuildTimeRemaining` → orphaned when slot model deleted. Delete it OR repurpose as settlement upgrade-countdown FX pointed at upgradeSeconds.
- Deleting 10s `OccupyTerritory` breaks `UIManager.cs:~517` (PopulateTerritory Occupy button) → repoint to `StartOccupyCurrent` or remove that branch.
- `ComputeMilitaryBonuses` + `HasBuiltTower` (battle path `LaunchBattle`) read `Slots`/`WholeHexState` → REWRITE ComputeMilitaryBonuses to sum settlement `DefenceBonus`; delete HasBuiltTower; drop/repoint `BattleContext.AttackerHasVision`.
- `HexTile.Init(int,VoronoiGen.Cell,…)` must be deleted in same commit as VoronoiGen.cs.
- `EnsureSlots()` in `InitHex` + `ClearAllSlots()` in `SetOwned` must be removed with the slot model.
MAJOR:
- **Banner-vs-settlement clicks NOT feasible with current colliders**: army `ArmyClickZone` SphereCollider (CharacterMover ~y0.35 r0.60) always wins the top-down ray over the thin hex slab. Fix: when parked, shrink/disable the army sphere + add a small banner collider NOT overlapping the hex footprint, OR arbitrate army-vs-tile priority in GameManager.Update's central raycast.
- Income/upkeep: guard Housing<=0 (no div-by-zero), clamp workforce bonus `Clamp01(people/Max(1,cap))`.
- Starvation death-spiral: scale upkeep by occupancy / allow downgrade/abandon / ensure Capital I is net-positive on Food alone. Don't soft-lock turn 1.
- People/Army HUD need a dedicated `OnPopulationChanged` event fired each income tick + after Found/Upgrade (resource event won't cover them).
- IsAlive guards on MoveArmy/HarvestResource/StartCamp/StartOccupyCurrent (battle already guarded).
- Gate HarvestResource on CapitalFounded SERVER-SIDE (HarvestCoroutine returns to CastleTile → NRE if null).
MINOR:
- `OnTerritoryOccupied` lambda never unsubscribed (store delegate, remove in OnDestroy).
- `CreateDefaultArmy` is 6+4=10; design wants 3+2=5/army; ArmyCap base 12 is PER-PLAYER total (2×5=10 ≤ 12 ok).
- `BuildCastleVisual`/`ShowCamp(1)` call `BuildingArt.BuildMesh(BuildingType.Castle)` → keep a capital/castle mesh case when enum overhauled; ensure icon switch covers new types.
- `HexName` (UIManager ~204) reads WholeHexState → rewrite for settlement tier/name.
- `IsManaging` dismiss raycast refs `BuildSlotMarker` (GameManager ~190) → remove the whole IsManaging block with the Develop flow.
Balance (prototype; MMO later): tier income grows SUB-linear vs cost (so expanding land stays competitive with upgrading); ArmyCap must stay ≤ battle-sim capacity (~10/side now); Capital I net-positive Food.

## ✅ P1 COMPLETE & VERIFIED (2026-06-24)
Full pipeline done: design(3 agents)→design-audit(3)→implement→compile→integration+UX audit(2)→fold fixes→recompile+recapture. Final headless: 0 CS errors, exit 0, playmode_errors=0. Screenshots confirm gold-dome palace landmark readable, warmer terracotta roofs among stone, restructured HUD (Food/Wood/Stone/Mana/People/Army right-aligned). All audit blockers/majors fixed. Art roof-grey root cause was double-darkening (fake-AO×dark-tex), fixed via roof-specific near-1.0 shade + vivified palette + brighter roof tex; trees cut to 2-3 desaturated perimeter; distinct tier silhouettes (Capital gold dome+scarlet / Town slate spire+blue / Keep merloned donjon+crimson).
Residual polish for P3/P4 (not blocking): finer roof vividness/tree tuning, full parchment UI reskin + font, army-count refresh only on OnPopulationChanged (combat casualties lag to next pop tick).

## P1 AUDIT FIXES (2026-06-24)
DONE by main loop (logic): B-1 capital double-build — TerritoryGroup.SetCastle(bool,target) overload; FoundCapital pins castle to founded tile. B-2 double-found — _founding flag set at FoundCapital() start + checked in CanFoundCapital. M-1 starving keeps — HexTile.SettleStarving flag; economy aggregation refactored to AggregateRealm(mark) used by Tick + RecomputePopulation; ComputeMilitaryBonuses skips starving; RecomputePopulation now runs B1 pass. Post-found opens capital scroll (OnTileSelected). Banner two-army angle idx0→(1,0,0.4).
IN PROGRESS (agents): art fixes roofs/trees/palace (agent aac19ae); UI polish HexName/upgrade-deltas/hide-zero-rows/chooser-numbers/HUD-used-cap/right-align/popup-title/lambda-unsub/starvation-warning (agent a88b7cb).
REMAINING after agents: recompile-verify + re-capture screenshots; then P2.
Integration audit verified CORRECT (no change): B1 loop converges, M3 rounding, no fresh-capital softlock, SetCastle same-tile no double-build, 3+2 fits battle deploy, all relocation paths un-park/re-park, RaycastAll M2 priority, chooser gating, build/upgrade FX no leak, attacker-from-territory logic, event wiring.
Deferred minors: cancel/refund for in-progress build (by-design gap); SetOwned(false) un-park (unreachable in PvE).

## P1 COMPILE+RUN VERIFIED (2026-06-24)
Unity 6000.0.72f1 headless `-executeMethod HeadlessPlaytest.Run`: **0 compiler errors, exit 0, playmode_errors=0**. Full flow ran clean: found capital → build Capital(5)/Town(3)/Keep(5) settlements (new BuildSettlement art) → economy tick, no runtime exceptions. Real screenshots at /tmp/hexconquest_{a,b,c}.png render dense fortified settlements + HUD People/Army-cap rows.
Visual flags for UX audit: roofs read mostly grey/brown (vivid terracotta/slate roof palette may not be tinting through); TreeProp density high (busy). BuildingArt agent also kept BuildMesh shim + legacy district icons (BuildingDef.cs retained — BuildingArt references BuildingType).

## P1 UI/UX AUDIT findings (2026-06-24) — to fold after integration audit
TOP 3 (art): (1) Roof colors not reaching screen — vivid terracotta/slate/brown/blue-grey roof palette not tinting through; only tree foliage shows warm color, buildings read grey-stone. Suspect: roof quads not getting saturated Roofs[] vertex color, OR M4 face-shade desaturating, OR roofs assigned stone family-mat. Fix in BuildingArt/BuildingTex/UnlitTexVertexColor (verify frag tex*color*_Color; lift roof-top shade toward 1.0). (2) Tree/foliage density far too high — dominates silhouette, buries buildings; cut TreeProp to a handful, perimeter/street only, off slot 0, desaturate. (3) Palace landmark not readable + tiers indistinguishable — make Palace taller w/ gold dome + tall royal banner above treeline; distinct silhouettes/banner colors per tree (Capital red dome / Town blue civic spire / Keep donjon+merlons).
MUST-FIX: action bar (Move/Camp/Occupy) not visible in shots — verify it appears once gameplay enabled (built UIManager ~1277, enabled at name-submit ~988). "People: 0/0" reads broken (test placed settlements via raw HexTile API bypassing RecomputePopulation — confirm it's only a test artifact; never show 0/0 when settlements exist).
SHOULD-FIX: Army HUD show used/cap not just cap (consistency w/ People row); upgrade scroll show next-tier stats/delta not just cost/time; hide zero stat rows (Town shows Army cap:+0 etc.); chooser show +income/+housing numbers + reason-when-disabled; floating white manage icon low-context (label/glyph); territory popup title static "Region" → real tile name; right-align HUD values, Stone shows "000" oddly — confirm format.
NICE-TO-HAVE (P4): unify accent color family on gold scroll cue now; defer parchment bg + font; consolidate redundant Move affordances.

## P1 IMPLEMENTATION STATUS (2026-06-24)
Design docs (audited, resolutions folded): docs/P1_DESIGN_art.md, P1_DESIGN_clicks.md, P1_DESIGN_economy.md.
DONE (by main loop):
- NEW Assets/Scripts/SettlementData.cs — SettleKind enum + Settlements.Get() 15-tier table (server-portable data; Stone upkeep dropped per audit B2).
- HexTile.cs — removed BuildSlot/Slots/WholeHex* + Voronoi Init + EnsureSlots; added unified Settlement model (Settle/SettleTier/SettleState/SettleTimeRemaining, HasSettlement, WholeHexBuilt, SetSettlementConstruction/Upgrading/Built, ClearSettlement, SpawnSettlementVisual→BuildingArt.BuildSettlement). SetCastle routes capital through settlement. ShowCamp uses light tents mesh (audit M1). Scale unified 1.1.
- GameManager.cs — full rewrite: Found-Capital start flow (own nothing, 2 armies on neutral land), People/PopCap/ArmyCap + OnPopulationChanged, occupancy-scaled economy Tick() with Keep-deactivation (audit B1) + no stone upkeep (B2) + round-half-up/floor (M3), settlement build/upgrade/abandon, RaycastAll click resolver + banner park lifecycle (clicks doc + audit M1/M2), ComputeMilitaryBonuses→settlement DefenceBonus, CreateDefaultArmy 3+2, removed district/whole-hex build methods + HasBuiltTower.
- BuildingConstructionFX.cs — repurposed to settlement countdown (InitSettlement, reads SettleTimeRemaining).
- ArmyClickHandler.cs — passive tag + public ArmyIndex (audit B2); NEW ArmyBanner.cs.
- CharacterMover.cs — SetParkedOnSettlement + BuildBanner (far-corner flag, ~45° two-army split per audit m1), _parked/_banners/_clickZones, DespawnArmy cleanup.
- Deleted VoronoiGen.cs.
IN PROGRESS (background agents):
- Art: BuildingArt.cs rewrite + new BuildingTex.cs + UnlitTexVertexColor.shader (MeshBuilder/family-materials/vertex-AO; agent a0b3aee).
- UI: UIManager.cs overhaul (settlement chooser, upgrade scroll, Found-Capital btn, People/ArmyCap HUD; agent a3ea1f7).
PENDING after agents return:
- Delete ~~HexManageController.cs~~ + BuildSlotMarker.cs (UIManager refs them until overhaul lands). ⚠️ **[SUPERSEDED 2026-06-28 by P-Core R3]** HexManageController was revived as the R3 drill-in "manage plots" controller — kept, not deleted (DRIFT-5).
- Audit both agent outputs; compile-verify (Unity headless, mind editor lockfile); then P1 integration + UX audits; then P2→P4.
Risk notes to verify in-engine: banner far-corner cross-hex near-rim click (clicks audit M3); settlement art vertex budget; capital spire vs flag height (m4).

## Status / next
- Awaiting user sign-off on P1 decisions (Found-Capital start flow + People/Army-cap/Upkeep) and the MMO approach.
- Both audits done & captured above. Next: implement P1 (settlements/capital) honoring the audit, then post-implementation audit.
- Editor test harnesses in Assets/Editor (HeadlessPlaytest.cs, GuiTour.cs) — compile-verify + headless frame capture via Unity 6000.0.72f1. Project is favorited in Unity Hub.
