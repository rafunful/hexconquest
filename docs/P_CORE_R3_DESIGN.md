# P-Core R3 — Small-Hex Plots + Drill-In (MY DESIGN draft, 2026-06-24)

Written BEFORE research (per process: own solution first → research → synthesize). Grounds the
locked R3 plan in actual current code. R3 = the HIGHEST-RISK phase. Goal: owned hexes can be
DRILLED INTO (camera zoom) to build resource-extractor / village STRUCTURES on their 7 inner
small hexes; restores the Food/Wood/Stone/Mana extractor economy R0 removed.

## MODEL RESOLUTION (the key decision)
Two-tier map: LARGE hexes, each with 7 inner SMALL hexes; region = several large hexes; ONE
settlement per region fills one large hex. Settlement hexes already use the **R2 building
container** for their inner space. So R3 small-hex structures live on **owned NON-settlement
hexes** — each such hex's 7 inner plots are buildable. (Locked: "plots buildable on owned
territory regardless of settlement"; "clicking manage district ZOOMS IN on the large hex to view
its 7 small hexes.") This cleanly avoids settlement-footprint vs plot collision:
- Owned hex WITH settlement → R2 (manage buildings).
- Owned hex WITHOUT settlement → R3 (drill in, build structures on 7 plots).

## EXISTING CODE TO REUSE
- Geometry: HexTile.SLOT_COUNT=7, SlotLocalPos(slot)/SlotWorldPos(slot), SubHexRadius, FillOrder.
- Camera: CameraController.FocusHex(tile,size,dur,onArrived) + RestoreView(dur,onDone) — eased glide EXISTS.
- Click: GameManager.Update raycast → OnTileClicked. Owned empty passable hex → OnOwnedHexClicked
  → UIManager chooser (Town/Keep). Owned+settlement → OnTileSelected → settlement scroll.
- Economy: AggregateRealm walks owned built settlements (extend to also walk owned hexes' Slots);
  Tick scales by occupancy; R0 left Wood with no source ("extractors restore it in R3").
- HexManageController was NEVER committed (not in git history) → build FRESH on FocusHex.

## DATA — NEW StructureCatalog.cs (mirror BuildingCatalog/SettlementData; pure data, no SO)
- `enum StructureKind { Farm, Lumberyard, Mine, MagicTower, Village, None=255 }`
- `struct StructureLevelDef`: Kind, byte Level, DisplayName/ShortTag/Description, Cost(Food,Wood,
  Stone,Gold,Mana), BuildSeconds, yields FoodPerTick/WoodPerTick/StonePerTick/ManaPerTick,
  HousingBonus (Village), MaxLevel.
- Levels: extractors Farm/Lumberyard/Mine/MagicTower maxL3; Village maxL5 (visual+pop grows).
- Biome gate `BuildableOn(kind, BiomeType, isMountain)`: Farm→Plains/Oasis; Lumberyard→Forest;
  Mine→Hills/Mountain(foothill); MagicTower→any passable land; Village→any passable non-mountain.
  `AvailableFor(HexTile)` = kinds whose BuildableOn matches the hex.
- Yields (draft, tune at playtest; FLAT — extractors aren't pop-throttled): Farm +2/+3/+5 Food;
  Lumberyard +2/+3/+5 Wood; Mine +2/+3/+5 Stone; MagicTower +1/+2/+3 Mana; Village +3/+5/+8/+12/+16
  Housing + small flat Food. Cost mostly Wood/Stone + some Gold, ~12-20 tick payback like R2.

## HexTile — plot state
- `class SmallHexStructure { StructureKind Kind; int Level; SlotState State; float TimeRemaining; }`
- `SmallHexStructure[] _slots` length 7 (lazy). Accessors: GetSlot(i), SlotStructure(i),
  HasFreePlot, BuiltStructureCount. Sum helpers for aggregation: SumStructureFood/Wood/Stone/Mana/
  Housing (built only). Cleared if the hex changes owner / on a guard.
- A hex can have plots ONLY when owned, passable, no settlement (assert in build gate).

## DRILL-IN — NEW HexManageController (MonoBehaviour, singleton like TerritoryInspector)
- `Enter(HexTile hex)`: guard owned/non-settlement; CameraController.FocusHex(hex, ~6f, 0.5f eased);
  set IsManaging=true (GameManager.Update already skips raycasts when TerritoryInspector.Instance
  active — add same skip for HexManageController so map clicks don't leak); show 7 semi-transparent
  sub-hex separator quads (only while managing) at SlotLocalPos; spawn the plot UI.
- INTERACTION (robust, no 2500×7 perma-colliders): a screen-space overlay of 7 plot buttons
  positioned each frame at Camera.WorldToScreenPoint(hex.SlotWorldPos(i)). Empty plot button →
  "build structure" mini-chooser (biome-allowed kinds w/ cost). Built plot button → info/upgrade.
  (Decision vs per-slot 3D colliders: overlay avoids perf + collider mgmt; pin to research Q5.)
- `Exit()`: RestoreView(0.4f), destroy separators + overlay, IsManaging=false. Trigger: click-out /
  Back button / ESC.

## GameManager — flow + economy
- Entry: add `OnManagePlotsRequested`/a `ManagePlots(hex)` → HexManageController.Enter. Surface a
  "Develop / Manage Plots" button in the owned-empty-hex chooser (UIManager PopulateChooser) AND a
  "Manage Plots" button in the settlement scroll? NO — settlement hexes use R2; plots are
  non-settlement. So entry = owned-empty-hex chooser gains "Develop Plots" button.
- Build flow: CanBuildStructure(hex,slot,kind) (owned, non-settlement, plot empty, biome-allowed,
  affordable) / StartStructure / CanUpgrade / coroutine — mirror R2's BuildingConstructionCoroutine
  (guard on hex ownership mid-build). Event OnStructuresChanged(hex).
- Aggregation: in AggregateRealm, ALSO walk every owned hex (not just settlements); add built
  structure yields → a.BaseFood/BaseWood(NEW)/BaseStone/BaseMana, Village HousingBonus → a.Housing.
  Add `BaseWood` to RealmAgg + `Wood += ...` in Tick (Wood finally has a source). Extractor yields
  FLAT (not occupancy-scaled) — they're worked by realm labor, not a local pop pool.
- Village pop: R3-min = Village adds Housing (realm cap) + flat yields, NO separate growing pool
  yet (defer per-village population pool to avoid risk; note it). Capital floor unaffected.

## SCOPE / RISK CONTROL (highest-risk phase)
MIN coherent R3 = drill-in zoom + 7-plot overlay + Farm/Lumberyard/Mine/MagicTower extractors +
biome gate + economy restore (Wood/Food/Stone/Mana). DEFER: Village per-pool growth (use Housing
only), per-structure unique 3D meshes (simple placeholder prop per kind for now), Mine SettleKind→
structure migration (KEEP existing Mine-as-SettleKind for now to avoid a destabilizing migration;
note the eventual reconciliation). Separators + overlay are the riskiest UI bits — validate live.

## OPEN Qs FOR RESEARCH (then synthesize)
zoom size/duration + disorientation; overlay vs 3D colliders; flat vs occupancy extractor yields;
plot count buildable (all 7? reserve center?); biome off-gate hide vs show-disabled; Village worth.

---

# SYNTHESIS (my design × researcher memo) — FINAL SPEC TO BUILD
Research validated the core (reuse FocusHex glide, 2D slot-panel not colliders, flat extractor
yields, biome hard-gate, min-scope). Adopted refinements + 1 critical correctness catch:

### LOCKED RULES
1. **Drill-in:** `CameraController.FocusHex(hex, ~6f ortho, 0.5f)` (tune size live to frame one
   large hex); fade the 7 sub-hex separator quads alpha 0→1 DURING the glide, out on exit. Keep
   neighbor hexes faintly visible (do NOT black out — preserves context). Exit via **ESC + a
   persistent Back button + click-outside** → `RestoreView(0.4f)`.
2. **Interaction = 2D screen-space 7-slot panel** while managing (NOT per-sub-hex colliders):
   place 7 plot buttons each frame at `Camera.main.WorldToScreenPoint(hex.SlotWorldPos(i))`. Empty
   plot → build mini-chooser; built plot → info/upgrade. Map click→slot by index.
3. **Plots:** 7 plots, ONE structure each, upgradable in place. (Research suggested reserving
   center for a Village core — DEFERRED as a refinement; all 7 buildable keeps R3 simpler/robust.)
4. **Biome gate = SHOW ALL kinds, DISABLE off-biome with a tooltip reason** ("Needs Forest") for
   discoverability. Rule: Farm→Plains/Oasis; Lumberyard→Forest; Mine→Hills/Mountain; MagicTower→any
   passable land; Village→any passable non-mountain.
5. **⭐ CRITICAL — extractor yields are FLAT, applied AFTER occupancy.** `Tick()` multiplies
   `a.BaseFood/BaseGold/BaseStone` by occupancy (~line 1090). Extractors must NOT go into those
   buckets. Add NEW RealmAgg flat buckets `FlatFood/FlatWood/FlatStone/FlatMana`; in Tick add them
   FLAT (like Mana already is): `Food += a.FlatFood; Wood += a.FlatWood; Stone += a.FlatStone;
   Mana += a.FlatMana;` AFTER the occupancy block. Wood's ONLY source = Lumberyard (FlatWood).
   Village `HousingBonus` → `a.Housing` (capacity; occupancy denom + PopCap) as normal.
6. **Static catalog** StructureCatalog.cs (no ScriptableObjects), mirror BuildingCatalog.

### CONCRETE CATALOG (cost = F,W,S,G,M ; secs ; yields) — tune at playtest
- **Farm** maxL3 (Food): L1 (0,20,0,0,0) 12s +2F; L2 (0,40,10,5,0) 20s +3F; L3 (0,75,25,15,0) 30s +5F
- **Lumberyard** maxL3 (Wood): L1 (0,0,20,0,0) 12s +2W; L2 (0,15,40,5,0) 20s +3W; L3 (0,35,70,15,0) 30s +5W
- **Mine** maxL3 (Stone): L1 (0,30,0,0,0) 14s +2S; L2 (0,55,0,10,0) 22s +3S; L3 (0,95,0,25,0) 32s +5S
- **MagicTower** maxL3 (Mana): L1 (20,20,20,0,0) 16s +1M; L2 (40,40,40,10,0) 26s +2M; L3 (70,70,70,25,0) 38s +3M
- **Village** maxL5 (Housing + a little Food): L1 (0,30,20,0,0) 16s +3H+1F; L2 (0,55,40,10,0) 26s +5H+1F;
  L3 (0,95,70,25,0) 36s +8H+2F; L4 (0,150,120,50,0) 48s +12H+2F; L5 (0,230,190,90,0) 60s +16H+3F

### EXACT INTEGRATION MAP
- HexTile geometry: SlotWorldPos(i)/SlotLocalPos(i) :762-770; SLOT_COUNT=7 :71; FillOrder in Settlements.
- Camera: CameraController.FocusHex/RestoreView :46/:57.
- Click: GameManager.Update raycast :155-195 (ADD `if (HexManageController.IsManaging) return;` near the
  TerritoryInspector skip :159). OnTileClicked :218; owned-empty branch → OnOwnedHexClicked :266/:281.
- Entry: UIManager chooser PopulateChooser (owned-empty Town/Keep) — ADD "Develop Plots" button →
  GameManager.ManagePlots(hex) → HexManageController.Enter(hex).
- Economy: RealmAgg struct :910 (+Flat buckets); AggregateRealm loop :929 — ADD a 2nd walk over ALL
  owned hexes summing built-structure yields (guard: skip if it's the settlement hex's own slots).
  Tick :980 — add flat buckets after occupancy block, before clamps :1006.
- Build flow: mirror R2 BuildingConstructionCoroutine :597 (guard hex ownership mid-build).
  Event OnStructuresChanged(HexTile). 5-resource CanAfford/Spend already exist (CanAffordBuilding/SpendBuilding) — reuse for StructureLevelDef.Cost (or add parallel).

### AUDIT OUTCOME (2 auditors + user steer, 2026-06-24) — applied
- **Village (user-requested fix, supersedes the DEFER below):** as first built, Village raised the
  pop cap but, with no pool to fill it, inflated the occupancy denominator → THROTTLED all settlement
  income (net-negative trap; both auditors flagged). FIX: implemented a per-village population pool —
  a non-settlement hex with built Village(s) now grows SettlePopulation toward its Σ Village Housing
  (GrowSettlements handles settlement XOR village hex), and that pop counts toward realm People
  (AggregateRealm 2nd walk). So Village is now a real, fillable flat pop-limit increase that helps.
  ClearSlots resets the village pop on non-settlement hexes.
- **BUG (medium) settlement-over-plots collision:** could found a settlement on a hex that already
  had structures → structures dormant + revived free after abandon. FIX: CanBuildSettlement rejects
  `hex.HasAnyPlotStructure` (new HexTile prop). A hex is now plots XOR settlement.
- **Wood soft-lock:** Lumberyard was Forest-only (the only Wood source) → forest-less realms could
  soft-lock. FIX: Lumberyard now allowed on Forest OR Plains.
- **OnDestroy leak (low):** HexManageController now unsubscribes GameManager events in OnDestroy too.
- **KEPT (scaffolding, like R2's Shrine): MagicTower** — Mana still has no consumer until R4 (mages),
  so MagicTower is low-value now but not harmful; Mana accumulates like Gold. Tagged in UI.
- **DEFERRED to R4 (documented, not bugs):** real resource SINK + soft storage cap (flat extractors
  inflate stockpiles, but harmless with no consumer yet); Mine SettleKind vs StructureKind.Mine
  duplication; fold the 2nd aggregation walk into the 1st (perf, negligible now); reduce the manage-
  panel per-tick rebuild (UX nit — validate in play-through).
- Verified: fast harness + ground-truth = 0 CS errors after fixes.

### DEFER (risk control): ~~Village per-pool population growth~~ (NOW IMPLEMENTED per user); Mine
SettleKind→structure migration (KEEP Mine as a SettleKind — do NOT migrate now); per-structure unique
3D meshes (one simple colored placeholder prop per kind at the plot for now); adjacency bonuses;
structure removal/relocation; center-plot reservation. Note all as known deferrals.
