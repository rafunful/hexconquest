# P1 Settlement Economy Spec (design agent output, 2026-06-24)

## 0. Currency mapping (4-resource HUD = Food/Wood/Stone/Mana, no gold)
- **Money := Mana** (realm treasury/coin). Towns produce it; pays upgrades.
- **Wood/Stone** NOT produced by settlements — come from existing resource-tile harvest (Wheat/Tree/Rock +1/tick, later P2 terrain). Settlements SPEND Wood/Stone on cost; Stone additionally drained by Keep/Capital upkeep.
- **Food** produced by Capital+Towns, consumed by Keep/Capital upkeep, gates pop growth.
- MoneyIncome col→Mana, FoodIncome col→Food.

## 1. Per-tier tables (cost = one-time build/upgrade; income/upkeep per 5s tick pre-workforce; Footprint order [0,1,4,2,5,3,6]; Def additive into battle defMult Min(1+Σ,2.5))

CAPITAL (founded; net-positive Food alone; no soft-lock):
| Tier | Cost F/W/S/M | Time | Foot | Money | Food | Housing | ArmyCap | UpkF | UpkS | Def |
|---|---|---|---|---|---|---|---|---|---|---|
|I|0/0/0/0|8|3|2|4|6|0|0|0|0.10|
|II|40/60/30/20|30|4|4|6|10|2|1|0|0.18|
|III|80/120/90/60|60|5|7|9|16|4|2|1|0.28|
|IV|150/220/200/140|110|6|11|12|24|6|4|2|0.40|
|V|260/380/380/300|180|7|16|16|34|8|6|4|0.55|
Capital net Food @full occupancy: +4/+5/+7/+8/+10 always positive. Tier I free+8s → turn 1 no soft-lock.

TOWN (Money+Pop, NO upkeep, no army cap):
| Tier | Cost F/W/S/M | Time | Foot | Money | Food | Housing | ArmyCap | UpkF | UpkS | Def |
|---|---|---|---|---|---|---|---|---|---|---|
|Small Town|0/30/10/0|15|1|3|1|3|0|0|0|0.05|
|Large Town|20/70/40/0|35|2|6|2|6|0|0|0|0.08|
|City|60/150/110/40|70|4|11|3|11|0|0|0|0.12|
|Metropolis|120/280/240/120|120|5|18|4|18|0|0|0|0.16|
|Megalopolis|220/460/420/260|190|7|27|6|28|0|0|0|0.20|

KEEP (Housing+ArmyCap+UPKEEP, little money):
| Tier | Cost F/W/S/M | Time | Foot | Money | Food | Housing | ArmyCap | UpkF | UpkS | Def |
|---|---|---|---|---|---|---|---|---|---|---|
|Keep|0/40/40/0|20|1|0|0|4|2|2|1|0.25|
|Bastion|20/90/100/0|45|2|1|0|7|3|3|2|0.40|
|Stronghold|40/170/220/40|85|4|1|0|11|4|5|3|0.60|
|Fortress|90/300/400/120|140|5|2|0|16|5|7|5|0.85|
|Citadel|160/480/640/260|210|7|2|0|22|6|10|7|1.10|

Index: `Kind*5 + (Tier-1)`, Kind 0=Capital,1=Town,2=Keep.

## 2. Income/population tick (every 5s)
Constants: TICK=5s, ARMY_CAP_BASE=12, MIN_CORE_POP=1 (while Capital exists), GROWTH=0.05, EMIGRATE=0.10.
Anti-death-spiral: BOTH production AND upkeep scale by occupancy=Clamp01(people/housing). Every tier net-positive @full occupancy → realm net-positive at every occupancy≤1; reaches 0 only when people=0 (can't, core pop guaranteed).
```
on 5s tick (skip if !GameplayEnabled):
 // 1 aggregate owned settlements (data loop over Tiers[])
 baseFood=baseMoney=housing=armyCapBonus=upkF=upkS=0; defSum=0; harvestWood=harvestStone=harvestFood=0
 for each owned tile t:
   add t resource-tile harvest → harvestFood/Wood/Stone
   if t.Settlement!=null: s=Tiers[t.Settlement.Kind*5+(t.Settlement.Tier-1)]
     baseFood+=s.FoodIncome; baseMoney+=s.MoneyIncome; housing+=s.Housing
     armyCapBonus+=s.ArmyCapBonus; upkF+=s.UpkeepFood; upkS+=s.UpkeepStone; defSum+=s.DefenceBonus
 // 2 occupancy — GUARD housing<=0
 occupancy = (housing<=0)?0f:Clamp01(people/(float)housing)
 // 3 realized production (harvest unscaled)
 Food += round(baseFood*occupancy)+harvestFood; Mana += round(baseMoney*occupancy)
 Wood += harvestWood; Stone += harvestStone
 // 4 upkeep scaled by SAME occupancy (death-spiral guard)
 payF=round(upkF*occupancy); payS=round(upkS*occupancy)
 foodDeficit=max(0,payF-Food); stoneDeficit=max(0,payS-Stone)
 Food=max(0,Food-payF); Stone=max(0,Stone-payS)
 // 5 pop growth/decay
 popCap=housing
 if(popCap<=0) people=0
 else if(foodDeficit>0) people-=ceil(people*EMIGRATE)
 else if(people<popCap) people=min(popCap,people+max(1,floor(people*GROWTH)))
 if(CapitalExists) people=max(MIN_CORE_POP,people)
 // 6 derived
 ArmyCap=ARMY_CAP_BASE+armyCapBonus
 battleDefMult=Clamp(1+defSum*(stoneDeficit>0?0.5:1f),1f,2.5f)
 // 7 clamp+notify
 clamp all ≥0; fire OnResourcesChanged(F,W,S,M); fire OnPopulationChanged(people,popCap,ArmyCap)
```

## 3. Starvation/abandon (non-soft-locking)
Food=0 w/ upkeep due: (1) pay partial, clamp at 0. (2) Food deficit→emigration not destruction (people-=ceil(people*0.10)) → lower occupancy next tick → lower upkeep AND production proportionally → slides to smaller sustainable equilibrium, nothing destroyed/lost. (3) Self-healing: once occupancy drops enough that round(upkeep*occupancy)≤Food income, deficit clears, growth resumes — damped negative feedback, not spiral. (4) Core guarantee: people≥1 while Capital exists. (5) Stone deficit→defensive decay only: battleDefMult uses 0.5×defSum while stone-deficit, no pop loss, auto-recovers. (6) Escape hatch: Keep/Capital scroll exposes Downgrade/Abandon → instantly removes that tier upkeep (refund 50% per CancelBuild convention). Capital net-positive Food every tier → fresh game can't starve.

## 4. Sub-linear income vs cumulative cost
BP=Food+Wood+Stone+Mana; Output=Money+Food.
Town cumulative: Small 40BP/4out(0.100); Large 170/8(0.047); City 530/14(0.026); Metro 1290/22(0.017); Mega 2650/33(0.0125). Monotonically falling = strongly sub-linear.
Expand vs upgrade: Metro→Mega = 1360BP/+11out (eff 0.0081); new Small Town = 40BP/+4out (eff 0.100) → expansion ~12× more cost-efficient → map stays contested. Deep upgrades bought for secondary benefits (Housing/ArmyCap/Defence/footprint/prestige), not ROI.
Capital I timeline (people start 3): tick1 occ0.50 +2F+1M→4ppl; tick2 occ0.67 +3F+1M→5; tick3 occ0.83 +3F+2M→6(cap); tick4+ occ1.00 +4F+2M→6 steady. Adding Keep tick4 (housing→10, occ→0.6) reduces both upkeep+production proportionally, net Food stays +1..+2.

## 5. ArmyCap math
Start: 2×(3 Sword+2 Archer)=10 total; BASE=12 → fits +2 headroom. ✅
FIX: CreateDefaultArmy (GameManager.cs:1092) currently 6+4=10/army(20>12) → change to 3 Sword+2 Archer.
Battle-sim: practical ~10 units/side. BASE 12 + ArmyCapBonus (Cap V +8, Citadel +6, stacking) → realm cap 20–40 = intentional realm-wide (multiple armies+future garrisons) NOT single-battle. REQUIRED clamp now: per-battle deploy/side = min(unitsInArmy, MaxUnitsPerSide=10); keep fielded army ≤5–6 in prototype. FLAG: BattleManager.MaxUnitsPerSide must rise with ArmyCap later or units>10 truncate. For P1 ArmyCapBonus governs total ownership/garrison only.

## 6. Data-oriented (rendering-decoupled, server-portable)
```csharp
public enum SettleKind:byte{Capital=0,Town=1,Keep=2}
public struct SettlementTier{ // blittable, no managed refs
  public SettleKind Kind; public byte Tier; // 1..5
  public int CostFood,CostWood,CostStone,CostMana; public float UpgradeSeconds; public byte Footprint;
  public int MoneyIncome,FoodIncome,Housing,ArmyCapBonus,UpkeepFood,UpkeepStone; public float DefenceBonus;
}
static readonly SettlementTier[] Tiers={ /*Capital I..V, Town I..V, Keep I..V — values from §1*/ };
// lookup Tiers[(int)kind*5+(tier-1)] — no alloc, cache-friendly, ships to headless server unchanged
```

## AUDIT RESOLUTIONS (folded 2026-06-24 — OVERRIDE conflicting text above)
- **B1 dead-equilibrium (Keep-heavy realms go net-negative food even at full occupancy → pop grinds to 1, realm produces nothing):** The occupancy-scaling guarantee is FALSE because Keeps have FoodIncome=0 but UpkeepFood>0. FIX = **insolvency deactivates Keeps instead of starving the whole populace.** New rule each tick: compute net food at current occupancy; if it would force Food to 0 with a remaining deficit, **deactivate Keeps one at a time (highest UpkeepFood first) until the realm is food-neutral.** A deactivated ("unmanned/starving") Keep contributes 0 upkeep AND 0 ArmyCap/Defence bonus, and shows a starving icon; it auto-reactivates when sustained food surplus exists. This makes over-building Keeps self-limit by losing the MILITARY benefit you built them for (a clean strategic tradeoff) while Capital+Towns keep producing — no dead 0-production state, fully recoverable. Population emigration (§3) still applies but only as a secondary soft pressure, never to economic death. Realm invariant to surface in UI: **ΣFoodIncome ≥ ΣActiveUpkeepFood**.
- **B2 Stone under-sourced (build + upkeep both drain Stone; only Rock tiles +1/tick supply it):** FIX = **upkeep is FOOD-ONLY. Drop UpkeepStone entirely from every tier.** Stone becomes a one-time BUILD cost only (bankable from Rock harvest), not a perpetual drain. Remove the "stone deficit → wall crumble / 0.5×defSum" mechanic (it depended on the perpetual drain). battleDefMult = Clamp(1+defSum,1,2.5) unconditionally. The UpkS columns in §1 are now all 0; keep the Stone BUILD costs but note P2 terrain must ensure adequate Rock tiles near spawns.
- **M1 MaxUnitsPerSide is fictional; real deploy cap = 7×(attacker territory hexes), excess SILENTLY truncates (BattleManager formation):** Largely MITIGATED by the CreateDefaultArmy 6+4→3+2 fix — a 5-unit army fits even a single-hex territory's 7 slots. For P1 that's sufficient (no recruitment exists; nothing consumes ArmyCap yet). LATER: add an explicit `MaxUnitsPerSide` + pre-battle selection UI when recruitment ships; until then ArmyCapBonus governs ownership/garrison totals only, never single-battle deployment.
- **M2 opening economy / starting stockpile:** KEEP the current **500/500/500/500** start for the prototype (GameManager.cs:167) — there is NO opening lock under it (player trivially affords first Keep/Town/Capital II). Capital I founding is free. Mana flows once any Town is built (harvest Wood/Stone → build Small Town → Mana income). EXPLICITLY: do not reduce the start stockpile in P1. (Revisit start values during MMO balance pass.)
- **M3 rounding pinned:** production = **round-half-up** via `Mathf.FloorToInt(x + 0.5f)` (NOT Mathf.RoundToInt — that's banker's rounding). Upkeep = **floor** (`Mathf.FloorToInt`) — player-friendly, and helps avoid B1 edge cases. Pin these exactly in code.
- **Active-upkeep note for §2 tick:** step 1 aggregation must sum upkeep/bonuses only from ACTIVE (non-deactivated) Keeps; step 4 runs the B1 deactivation pass BEFORE deducting; OnPopulationChanged should also carry active/total Keep count for the UI starvation indicator.
- **Verified CORRECT (no change):** Capital I tick trace (3→6 ppl, +Food/+Money match table), all §4 sub-linear ratios + 12.35× expansion advantage, Capital net-food +4/+5/+7/+8/+10 (lone capital never starves), CreateDefaultArmy really is 6+4 (fix to 3+2), defMult clamp Min(1+Σ,2.5) at GameManager.cs:1073, OnResourcesChanged(F,W,S,M) order, Mana-as-build-currency already (no conflict), 50% refund NOT exploitable (always net-negative). HarvestResource active path also awards tile.ResourceValue (line 566) — a 2nd source; keep consistent.

## Coder notes
- Money→Mana. Wood/Stone harvest/terrain-sourced; settlements only spend (+Stone upkeep).
- Rewrite PassiveIncomeCoroutine to §2; delete old slot/whole-hex income loops.
- Rewrite ComputeMilitaryBonuses to sum SettlementTier.DefenceBonus over attacking territory tiles; keep Min(1+Σ,2.5) clamp.
- Add OnPopulationChanged(people,popCap,ArmyCap); fire in tick + after Found/Upgrade/Abandon.
- Fix CreateDefaultArmy→3+2. Guard housing<=0; clamp every resource≥0.
Files: GameManager.cs, UnitData.cs, docs/OVERHAUL_PLAN.md.
