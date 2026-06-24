# P-Core R2 — Building Container (design, 2026-06-24)

Grounds the locked R2 plan (docs/P_CORE_BUILD_PLAN.md) in the ACTUAL current code. R0+R1
verified done; build clean (0 CS errors). R2 = settlement becomes a container of upgradable
internal buildings, layered ON TOP of the existing settlement "shell" (Settle/SettleTier/
SettleState on HexTile). No drill-in, no small-hex plots (that's R3) — buildings are managed
from the existing settlement scroll.

## Existing model (unchanged)
- Settlement SHELL lives on HexTile: `Settle` (SettleKind Capital/Town/Keep/Mine), `SettleTier`
  1..5 (ShellTier — size/visual/income/housing via SettlementData tables), `SettleState`.
- Economy: `AggregateRealm()` walks owned built settlements → sums income/housing/upkeep/People,
  runs B1 keep-starvation pass; `Tick()` scales income by occupancy = People/Housing.
- Battle: `ComputeMilitaryBonuses()` sums `SettlementTier.DefenceBonus` over defender hexes →
  `BattleContext.DefenderDefenceMult`.
- `BuildingDef.cs` / `BuildingType` / `BuildingDefs` = LEGACY P1 district model, now referenced
  ONLY by BuildingArt.cs (art primitives). NOT the gameplay layer. Left untouched; R2 adds a
  NEW catalog rather than mutating that.

## R2 data layer — NEW file BuildingCatalog.cs
- `enum BuildingKind` — universal: Market, Housing, Walls, Tavern, Smithy, Shrine, Barracks,
  Apothecary; capital-only: RoyalPalace, RoyalBarracks, GrandArena, RoyalLibrary,
  AdventurersTavern, RoyalForge; deferred stubs (enum only, not in table yet): Roads, Bank,
  Council, Embassy.
- `struct BuildingLevelDef`: Cost(Food,Wood,Stone,Gold,Mana), BuildSeconds, and modifier payload:
  GoldPerTick, FoodPerTick, ManaPerTick, HousingBonus, ArmyCapBonus, DefenceBonus (fraction),
  plus R4-forward flags carried-but-unused now: EnablesRecruit (Barracks/RoyalBarracks),
  HealRate (Apothecary). DisplayName/ShortTag/Description per (kind, level).
- `BuildingCatalog`: keyed by (BuildingKind, level) → `Get(kind, level)`, `MaxLevel(kind)`,
  `IsCapitalOnly(kind)`, `AvailableFor(SettleKind)` (Mine = none; Town/Keep = universal;
  Capital = universal + capital-only), `All`.
- FUNCTIONAL now (modifiers aggregated): Market→Gold, Tavern→Gold, GrandArena→Gold,
  Housing→Housing(PopCap), Shrine→Mana, Smithy→ArmyCap, Walls→Defence, RoyalBarracks→ArmyCap,
  RoyalPalace→small Gold. STUB-VISUAL (flags carried, no effect until R4): Barracks,
  Apothecary, RoyalLibrary, AdventurersTavern, RoyalForge.

## HexTile.cs
- `class SettlementBuilding { BuildingKind Kind; int Level; SlotState State; float TimeRemaining; }`
- `List<SettlementBuilding> Buildings` on HexTile (created lazily; cleared in ClearSettlement).
- Helpers: `GetBuilding(kind)`, `BuildingCount` (built+under-construction), `BuildingSlotCap`
  = 2 + SettleTier (gives ShellTier purpose; Capital same formula, its tier runs higher),
  `SumBuildingDefence()` (built, non-starving), and accessor for aggregation.
- Buildings exist only while the shell is Built; ClearSettlement drops them.

## GameManager.cs
- Build flow: `CanBuildBuilding(hex,kind)` (owned, shell Built, kind AvailableFor, not already
  present, slot cap, affordable), `StartBuilding(hex,kind)` (spend L1 cost, add building
  UnderConstruction, coroutine), `CanUpgradeBuilding`/`StartUpgradeBuilding` (next level, cost,
  coroutine), `BuildingBuildCoroutine` (mirror SettlementBuildCoroutine; on finish set Built +
  RecomputePopulation + fire OnBuildingsChanged).
- Aggregation: extend `RealmAgg` with building gold/food/mana/housing/armycap; in AggregateRealm
  loop, for each built settlement add `SumBuildings...`. In Tick: building Gold/Food scale by
  occupancy like settlement income; Mana added (flat); Housing folds into a.Housing (→ PopCap &
  occupancy); ArmyCap folds into ArmyCapBonus.
- Battle: ComputeMilitaryBonuses adds `h.SumBuildingDefence()` to def.
- New event `OnBuildingsChanged?(HexTile)` for UI refresh.

## UIManager.cs
- In PopulateSettlement (Built state, after upgrade section, before Wall/Abandon): a "Buildings
  n/cap" header, a row per existing building (name Ln, ShortTag, Upgrade btn w/ cost when not
  max), then an "Add building" sub-list of AvailableFor kinds not yet present (name, cost, time,
  Build btn, gated by CanBuildBuilding). Reuses AddStatLine/NewBtn/PopIn. Subscribe
  OnBuildingsChanged → if the changed hex is the open one, repopulate.
- Mine settlements show no building section (AvailableFor empty).

## Out of scope (later phases): per-building 3D visuals (stub for now — modifiers only),
small-hex plots/drill-in (R3), recruitment/heal actual effects (R4), capital projects
(Roads/Bank/Council/Embassy). Tuning numbers are placeholders, tune at playtest.

---

# SYNTHESIS (my design × researcher memo) — FINAL SPEC TO BUILD

Researcher validated the core (one-of-each upgradable, slot cap `2+SettleTier`, additive
modifiers, occupancy-scaled income, static catalog/no-ScriptableObjects). Adopted refinements:

### LOCKED RULES
1. **Slot cap = `2 + SettleTier`** (built + under-construction count against it). Shown "Buildings n/cap".
2. **One of each kind per settlement, upgradable.** Kind availability = `AvailableFor(SettleKind)`:
   Mine→none; Town/Keep→universal set; Capital→universal + capital-only set.
3. **Prerequisite (NEW, from research) = building level ≤ SettleTier.** Effective max upgrade =
   `min(MaxLevel(kind), SettleTier)`. When next level > SettleTier, Upgrade is disabled with hint
   "Requires settlement tier N". (Reuses existing tier data; no inter-building dependency graph.)
4. **Modifiers additive.** Aggregation (in AggregateRealm per built settlement, summing built
   buildings):
   - Gold/tick → add to `a.BaseGold`; Food/tick → `a.BaseFood`  (→ scaled by occupancy in Tick, like shell income).
   - Mana/tick → new `a.BaseMana` (applied FLAT in Tick: `Mana += a.BaseMana`; Mana isn't pop-driven).
   - Housing → `a.Housing` (capacity; raises PopCap AND occupancy denominator — correct).
   - ArmyCap → `a.ArmyCapBonus` (always-active capital-style bucket, not B1-gated).
   - Defence → summed in `ComputeMilitaryBonuses` (skip starving hex, same as shell), additive into the existing `Min(1+Σ,2.5)` clamp.
5. **Cost/payback curve:** L1 econ payback ~12–20 ticks; per-level cost ×~1.7, yield ×~1.45.

### CONCRETE CATALOG (cost = Food,Wood,Stone,Gold,Mana ; secs ; modifier) — tune later
UNIVERSAL (Town/Keep/Capital):
- **Market** (Gold) maxL3: L1 (0,30,20,0,0) 12s +2 gold; L2 (0,55,40,10,0) 20s +3; L3 (0,95,70,25,0) 32s +5
- **Housing** (Housing,+slight gold) maxL3: L1 (0,25,15,0,0) 12s +3 house +1 gold; L2 (0,45,30,5,0) 20s +5 house +1 gold; L3 (0,80,55,15,0) 32s +8 house +2 gold
- **Walls** (Defence) maxL3: L1 (0,10,40,0,0) 14s +0.15; L2 (0,20,80,10,0) 24s +0.25; L3 (0,40,150,25,0) 36s +0.40
- **Tavern** (Gold+Food) maxL2: L1 (20,30,10,0,0) 12s +1 gold +1 food; L2 (40,60,25,10,0) 20s +2 gold +1 food
- **Smithy** (ArmyCap) maxL2: L1 (0,30,40,0,0) 14s +1 armycap; L2 (0,55,80,15,0) 24s +2 armycap
- **Shrine** (Mana) maxL2: L1 (20,20,20,0,0) 14s +1 mana; L2 (40,40,40,10,0) 24s +2 mana
- **Barracks** (STUB: EnablesRecruit for R4; +1 armycap now so not dead) maxL1: (0,40,40,20,0) 16s +1 armycap, EnablesRecruit=true
- **Apothecary** (STUB: HealRate=0.15 for R4; no effect now) maxL1: (20,30,30,0,0) 16s — desc "(healing active in a later update)"
CAPITAL-ONLY:
- **RoyalPalace** maxL1: (0,80,80,40,0) 20s +3 gold +4 house
- **RoyalBarracks** (ArmyCap; EnablesRecruit) maxL2: L1 (0,80,100,30,0) 22s +3 armycap EnablesRecruit; L2 (0,150,200,80,0) 36s +5 armycap
- **GrandArena** (Gold) maxL1: (0,100,80,50,0) 22s +4 gold
- **RoyalLibrary** (STUB research) maxL1: (0,80,80,60,20) 24s +1 mana
- **AdventurersTavern** (STUB heroes) maxL1: (60,80,40,40,0) 22s +2 gold
- **RoyalForge** (STUB equipment) maxL1: (0,100,150,60,0) 26s — no effect now
DEFERRED (enum only, not in table): Roads, Bank, Council, Embassy.

### AUDIT OUTCOME (2 auditors, 2026-06-24) — applied
Code-correctness auditor found 1 HIGH + 2 minor; design/balance auditor found curve + coherence issues. FIXED:
- **HIGH (Housing reduced income):** building HousingBonus raised the occupancy denominator (a.Housing) but per-settlement growth was still capped at SHELL housing, so pop never filled the new capacity → occupancy dropped → ALL income scaled down. Fix: GrowSettlements cap now = shellHousing + `HexTile.SumBuildingHousing()` (new helper). Housing buildings now help, as intended.
- **MINOR (abandon-mid-build):** BuildingConstructionCoroutine guarded only on b.State, but ClearSettlement clears the list without flipping b.State → orphan completed + fired spurious recompute. Fix: coroutine now also watches `hex.SettleState == Built` (mirrors SettlementBuildCoroutine).
- **MINOR (upgrade ownership):** CanUpgradeBuilding now rejects `!hex.IsOwned` for parity with CanBuildBuilding.
- **DESIGN (Mana closed loop):** Shrine was the only Mana source and RoyalLibrary's 20-Mana build cost the only sink — a circular loop. Fix: RoyalLibrary paid in gold now; Mana just accumulates until a real consumer ships (R4), like Gold.
- **DESIGN (trap upgrades):** ×1.7 cost vs flat +1 marginal yield made upgrades not worth it. Modest bump: Market yields 2/4/7 (was 2/3/5), Housing 3/6/10 (was 3/5/8). Finer balance deferred to live playtest (avoid over-tuning without play data — per appraisal).
- **KNOWN/ACCEPTED (deliberate, depth-first ordering):** 7 of 14 kinds carry stats inert until later phases — ArmyCap (Smithy/Barracks/RoyalBarracks) does nothing until R4 recruitment; Mana (Shrine/RoyalLibrary) accumulates with no consumer until R4; Apothecary HealRate + RoyalForge are pure stubs. All are tagged "(… in a later update)" in the UI. This is scaffolding for R3/R4 per P_CORE_BUILD_PLAN, not a defect — flagged so it's a conscious choice. Re-verified: fast harness + ground-truth = 0 CS errors.

### EXACT INTEGRATION MAP (current code)
- HexTile shell fields at HexTile.cs:65-69; ClearSettlement HexTile.cs:753; SetSettlementBuilt:740.
- GameManager build/upgrade flow: CanBuildSettlement:424 / StartSettlement:454 / StartUpgrade:472 /
  SettlementBuildCoroutine:483 / AbandonSettlement:505 — mirror these for buildings.
- AggregateRealm:921 (RealmAgg struct:910, loop adds at :936-940); Tick:980 (occupancy:986, applies
  income:989-991, Mana clamp:1007, fires events:1009-1010); RecomputePopulation:1044.
- ComputeMilitaryBonuses:1089 (add building defence at :1097, respect SettleStarving:1096).
- Events: OnSettlementChanged:101 — ADD `OnBuildingsChanged(HexTile)`. Spend():520 / CanAffordTier:517 reuse for BuildCost (extend to 5-resource incl Gold+Mana).
- UIManager PopulateSettlement:708 (built branch :742-819; insert building section after upgrade
  section ~:800, before Wall/Abandon :802). Helpers: AddStatLine, NewBtn, NewTxt, PopIn. Subscribe
  OnBuildingsChanged near other GM event subscriptions; repopulate if changed hex == open `_settleTile`.
- Legacy BuildingDef.cs/BuildingType/BuildingDefs = art-only (BuildingArt.cs) — DO NOT touch; new catalog is separate.
