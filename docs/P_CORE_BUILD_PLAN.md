# P-Core 4X Re-Architecture — BUILD PLAN (awaiting user sign-off, 2026-06-24)

Scope: LARGE re-architecture (not a patch). Current = "whole-hex settlement, many per region, 7 inner hexes art-only." New = "ONE settlement per region, settlement = building container, 7 inner hexes = buildable plots." Two net-new pillars: building-container + buildable inner plots.

## TARGET DATA ARCHITECTURE (data-oriented)
- **Currency:** rename Mana(money)→**Gold** (GameManager.Mana, SettlementTier.MoneyIncome→GoldIncome, CostMana→CostGold, BuildingDef.ManaPerTick→GoldPerTick); ADD new **Mana**(magic) pool (from Magic Towers). OnResourcesChanged → 5-arg (Food,Wood,Stone,Gold,Mana).
- **Settlement** (one per region, fills large hex): SettleKind {Town,Keep,Capital} (Mine REMOVED→structure). ShellTier 1-5 (size/visual, existing tier tables). Population (per-settlement). Buildings[] (BuildingKind+Level+SlotState). BuildingTable keyed (BuildingKind,Level)→cost/secs/modifier payload (EXTEND existing BuildingDef — it's ~70% there; keep SlotState/BuildingCategory which are in-use).
  BuildingKind: universal Market/Walls/Housing/Tavern/Smithy/Shrine/Barracks/Apothecary; capital RoyalBarracks/RoyalPalace/GrandArena/RoyalLibrary/AdventurersTavern/RoyalForge; projects Roads/Bank/Council/Embassy (deferred/stub).
- **Small-hex structures** (HexTile.Slots[7], currently art-only → gain state): StructureKind {Village,Mine,Farm,Lumberyard,MagicTower}+Level+SlotState. StructureTable→cost/secs/yield (Farm→Food,Lumber→Wood,Mine→Stone,MagicTower→Mana, Village→pop-limit+modifiers). Biome gates what's buildable (replaces AssignBiomeResources). Don't count vs one-settlement-per-region.
- **Population:** per-settlement + per-village pools; GameManager.People = DERIVED sum; PopCap = Σ housing caps. MagePop = floor(HumanPop/1000) separate.
- **Units:** UnitType {Swordsman,Spearman,Archer,Knight,Siege,Mage} + per-type stats + UpkeepFood/UpkeepGold + 6×6 RPS CounterMult (applied in BattleUnit at damage). Mages from MagePop.
- **Army:** start with ZERO armies (no spawn at found). CanRaiseArmies once a Barracks built. MaxRaisable=floor(HumanPop*0.10). RaiseArmy(settlement,type,count) 5s + DisbandFromArmy/DisbandEven. Upkeep charged in Tick.

## FILE VERDICTS
REUSE+EXTEND: BuildingDef.cs (→building table), BuildingArt.cs (legacy district primitives = small-hex + building-prop art), BattleContext (mult fields exist), TerritoryGroup (regions). NEW: SettlementState/SmallHexStructure/StructureTable. REWRITE: GameManager (economy/army/harvest-removal/defender-fix — largest), UIManager (building-mgmt panel + army menu + plot panel, delete harvest), HexTile (Slots[7] state+plots), UnitData (6 types+RPS), SettlementData (drop Mine, rename). DELETE: HarvestResource, resource tiles (Resource/SetResource/BuildResourceIcon), AssignBiomeResources, SettleKind.Mine.

## CORE-FIRST PHASES (each compiles + playtestable)
- **R0** (S/LOW): rename Mana→Gold + add Mana-magic + 5-arg event; DELETE harvest + resource tiles + AssignBiomeResources. Runs (no income till R3 — ok).
- **R1** (M/MED): per-settlement Population; GameManager.People = derived sum; rewrite growth per-pool. RISK: AggregateRealm/Tick math dense (occupancy/Keep-starvation) → per-settlement = regression-prone (diff outputs).
- **R2** (L/MED-HI): building-container (Buildings[]+BuildingTable, build/upgrade flow + UI panel, modifier aggregation→Tick, Walls→Defence). Functional: Market/Walls/Housing; rest stub-visual.
- **R3** (L-XL/**HIGHEST RISK** ⭐): HexTile.Slots[7] interactive + structures + biome-gate → restore economy (replace harvest) + Mana. FORK: **R3-min** = "manage plots" UI panel with 7 slot buttons (no new colliders/zoom — RECOMMENDED core-first) vs **R3-full** = per-slot colliders + zoom drill-in (new interaction layer, defer).
- **R4** (L/MED): 6 unit types+RPS+upkeep; barracks gate; army menu (raise-points/type-picker/RAISED-MAX/5s/disband per-army+even/double-click focus); mages from MagePop; heal-on-station (Apothecary); combat payout (plunder+captured pop); remove start-armies.
- → FULL PLAYTEST. No win/lose, no AI (deferred).
BIGGEST RISK: R3 interactive plots (mitigate R3-min). Runner-up: R1 per-settlement tick rewrite.

## DEFER/CUT: heroes, tech/research, forge/equipment, roads/bank/council, alliances(Embassy), AI opponent, win/lose, MMO/save, R3-full drill-in. Stub-visual buildings: Shrine/GrandArena/RoyalPalace(instant perk)/RoyalLibrary/AdventurersTavern/RoyalForge/Roads/Bank/Council/Embassy.

## BUILD STATUS
- ✅ **R0 DONE + verified** (2026-06-24): Mana(money)→Gold rename + new Mana(magic) pool + 5-arg OnResourcesChanged + Gold/Mana HUD rows + harvest/resource-tile system removed (HarvestResource/Coroutine deleted, AssignBiomeResources no longer called, harvest income gone from Tick/AggregateRealm). 0 CS errors, exit 0, playmode_errors=0. Income now from settlements only until R3 extractors (expected).
- ▶ R1 IN PROGRESS: per-settlement population.

## ANIMATION REQUIREMENT (user 2026-06-24): R3 zoom-in/out must be SMOOTH (eased camera glide, not a snap), and ANIMATIONS IN GENERAL polished — UI pop/transition animations, building-construction/upgrade, army raise, settlement growth, etc. Apply throughout (reuse PopIn + CameraController.FocusHex eased glide; smooth all camera + UI transitions).

## DECISIONS LOCKED (user 2026-06-24)
- **R3 = DRILL-IN (option B):** clicking "manage district" ZOOMS IN on the large hex to view its 7 small hexes, with SEMI-TRANSPARENT separation lines shown ONLY when zoomed in (hidden zoomed out). Build structures per small hex in that view. NOTE: the game previously HAD this (the deleted HexManageController + CameraController.FocusHex/RestoreView zoom) → REVIVE/adapt it, don't invent from scratch. (Raises R3 effort but prior art mitigates.)
- **Capital IS its region's only settlement** (its region can't also hold a Town). A region does NOT need a settlement before building small-hex plots (plots buildable on owned territory regardless).
- **Mages:** raising a mage CONSUMES the MagePop pool; mage recruitment cap = **40% of total MagePop** (vs 10% of human pop for normal units).
- **Settlement-management UI must show the settlement's POPULATION in its description.**
- 5-arg OnResourcesChanged (Food/Wood/Stone/Gold/Mana): yes.
- DEFAULT (unanswered, flag to user): settlements UPGRADE WITHIN their tree only (no Town↔Keep switch); a settlement can be ABANDONED then re-placed (reuse AbandonSettlement). Correct if wrong.
TUNING (placeholder for now, tune at playtest): per-settlement growth curve, village pop/modifier numbers, per-building modifier values (seed from old BuildingDef), extractor yields + pop-coupling, 6×6 RPS matrix + magnitude (±50%?), new-unit stats+upkeep.
