# P-Core "Make It a Game" — design (2026-06-24) — AWAITING USER REVIEW before build

## ⭐⭐ USER REVISION (2026-06-24) — EXPANDS P-Core into a deeper 4X. This SUPERSEDES the minimal version below where they conflict. Captured verbatim-intent; pending clarifications before build.

### CONFIRMED MODEL (clarified 2026-06-24) — TWO-TIER (large-hex settlements + small-hex structures)
- **Map:** grid of LARGE hexes; each large hex has 7 inner SMALL hexes.
- **Region/Territory:** a CLAIMABLE territory = several LARGE hexes (TerritoryGroup); occupying claims them all.
- **SETTLEMENT = a big entity filling ONE whole LARGE hex. ONE settlement per region.** Types/trees: **Town** (Town→Large Town→City→Metropolis→Megalopolis), **Keep** (Keep→Bastion→Stronghold→Fortress→Citadel), **Capital**. Settlement CONTAINS internal upgradable BUILDINGS (all change visuals): Market/Walls/Housing/Tavern/Smithy/Shrine + capital Royal-* + military Apothecary.
- **SMALL-HEX STRUCTURES** (built on inner small hexes, biome-appropriate; **do NOT count toward one-settlement-per-region**): **Villages** (lvl 1-5, visual grows; +population limit + modifiers to buildings in the hex; Village ≠ Town, only ever stays a village), **Mines** (Stone, mountains), **Farms** (Food, plains), **Lumberyards** (Wood, forest), **Magic Towers** (generate Mana=magic). Mine is NOT a settlement.
- **POPULATION:** per-settlement AND per-village pools → kingdom total; growth/decline from farms/economy; drives regional resource generation.
- **RESOURCES:** Food (farms), Wood (lumberyards), Stone (mines), **Gold** (money — RENAME current Mana→Gold), **Mana** (magic — from Magic Towers; was not a separate resource before).
- CONFIRMED: this REPLACES P2's auto-assigned biome resource TILES (Wheat/Tree/Rock + army-harvest action) with BUILDABLE extractors (Farm/Mine/Lumberyard) on small hexes — biome still decides WHAT's buildable where. The "send army to harvest a resource tile" action is REMOVED; resources come from built extractors.

### ARMY (richer than minimal recruitment)
- Army raisable = **10% of population**. Via an **ARMY MANAGEMENT MENU**: select to raise army + delegate to an army (initially 2 armies). Raised units ARE counted in population but do NOT contribute economy modifiers, and have UPKEEP (food + gold). Raise takes 5s.
- Founding a city spawns NO army — user manually spawns. PREREQ: must enter capital management + build **BARRACKS** (capital visual gains barracks) before any army can be raised.
- Army menu lists capital + military settlements as raise points; user selects available units + clicks "raise army" near the desired listed settlement. DOUBLE-CLICK a settlement icon in the menu → camera focuses it. Player chooses unit TYPE.
- **Unit types: Swordsmen, Spearmen, Archer, Knight, Siege, Mage.** Each: varying upkeep; strength/weakness/neutral vs other types (RPS counters).
- **Mages SPECIAL:** separate population pool; one spawns per 1000 human population.
- The army menu also shows RAISED / MAX (current raised army out of max possible = 10% pop) and lets the user CONTROL it. **DISBAND** units via the menu: choose WHICH army to disband from, OR "on average from everyone" (spread the disband evenly across all armies). (Disbanding returns units to population + removes their upkeep.)

### BUILDINGS (major new pillar — multi-building per settlement, ALL upgradable, ALL change visuals)
CAPITAL buildings: Royal Barracks (raise-army fn; +raise%), Royal Palace (instant), Grand Arena (econ), Royal Library (research tech: higher-tier units, prod/econ boost, +army slots, strengthen soldiers, +hero slots/army), Adventurers Tavern (econ, recruit heroes, unlock recruit-hero), Royal Forge (forge+upgrade unit-specific & hero equipment).
CAPITAL PROJECTS: Roads (kingdom-wide prod modifier by region performance, big gold; visual roads between settlements avoiding impassable), Bank (deposit money, econ), Council (assign heroes→empire bonuses, several seats), Embassy (alliances — DEFERRED, building only).
ALL settlement/capital: Market (econ), Walls (start lvl1), Tavern (modifiers), Smithy (modifiers), Housing (+pop limit, slight gold), Shrine.
MILITARY settlements: Barracks, Apothecary (+healing rate for surviving army; also capital-buildable).

### KEPT from minimal: heal-on-station (Apothecary boosts), combat payout (plunder + captured population).
### DROPPED per user: WIN/LOSE capture-capital condition ("dont do this, im not sure i want such function").
### AI opponent: not objected to — keep on table, lower priority vs the systems above.

### IMPLIED MODEL CHANGES vs current code:
- Settlement = CONTAINER of multiple upgradable buildings (RE-introduces the per-settlement building layer P1 dropped for whole-hex tiers). Need: building slots/list per settlement, build+upgrade flow, modifier aggregation, per-building visuals.
- Population: per-settlement pools (currently one kingdom People). 
- Currency: user says "gold" repeatedly (army upkeep food+gold; bank money) — CLARIFY vs current Mana.
- DEEP systems to PHASE/DEFER: heroes (Tavern/Council/slots/equipment), tech (Library), forge/equipment, roads/bank, alliances. Core-first: population + buildings-with-modifiers + barracks→army-menu→raise-army(types+upkeep+RPS) + heal/payout.

---
# (Original minimal version below — kept for reference; superseded by the revision above where conflicting)


Minimal closing loop on existing systems. NO renderer/economy-math changes. Two playtestable milestones: M-A (recruit+payout+heal vs existing neutral garrisons, NO AI) and M-B (AI + win/lose).

## 1. RECRUITMENT (keystone — makes ArmyCap/People/Housing/Keeps finally matter)
Recruit at owned Built **Capital or Keep** with an army PARKED on it (reuse parked logic); units join THAT army's Units. Cost/unit: Swordsman 30 Food+10 Mana+**1 People**; Archer 20 Food+25 Mana+**1 People** (People consumption ties army size to Housing/growth). Gate: `CanRecruit = stationed army && TotalUnitsOwned() < ArmyCap && People>=1 && affordable`. ArmyCap (=12+Keep/Capital bonuses, already computed) = realm total; per-army SOFT-CAP 6 (battle arena = 7 slots/territory hex; avoids the silent-truncation M1 bug). Build time = short 4s per-unit coroutine (or instant MVP). UI: new Recruit card in the existing settlement scroll (`Army: N/ArmyCap` + +Sword/+Archer buttons). NEW GameManager: TotalUnitsOwned(), CanRecruit(), Recruit(). Effort ~0.5day, LOW risk (pure additions).

## 2. ARMY RECOVERY + COMBAT PAYOUT (stop the one-way drain)
Heal-on-station: in existing Tick(), stationed idle army on owned settled hex → each unit +15% MaxHP/tick (reuse IsSettled, no new timer). Payout in OnBattleComplete(won): plunder `loot=defeatedCount*15` split Food/Mana(+Wood/Stone) + ShowFloatingReward; annex `People += defeatedCount` (clamp PopCap). Loop: fight→plunder+people→recruit→fight. Effort ~2-3h, LOW.
**→ MILESTONE M-A playtestable here, vs EXISTING neutral garrisons, NO AI. Test before §3.**

## 3. MINIMAL FACTION + DUMB AI OPPONENT
Faction: HexTile/TerritoryGroup `int OwnerId {0 neutral,1 human,2 AI}`; IsOwned=OwnerId!=0; SetOwner(id); keep SetOwned(bool)=SetOwner(human) shim. AggregateRealm/IsGroupAdjacent filter OwnerId==1. AI red tint.
DO NOT do full N-PlayerState refactor (over-engineering trap). Lightweight `AIPlayer` MonoBehaviour: own capital + owned list + ONE army (CharacterMover idx 2) + flat `muster` budget (no occupancy economy). Greedy ladder per 3-4s tick: no capital→found far from player; muster→recruit (alt Sword/Archer, cap 6, ignores People); act if idle: Units<4→expand to nearest neutral HasBeast adjacent, else→attack nearest player territory adjacent / march to player capital. ~80 lines, existing HexPathfinder.
Combat faction-aware: **DEFENCE INVERSION FIX (3 lines)** — ComputeMilitaryBonuses over DEFENDER hexes → BattleContext.DefenderDefenceMult (BattleUnit ALREADY reads it, line 76-77), AttackerDefenceMult=1. LaunchBattle/BattleTerritory accept AI attacker + player/AI defender (DefenderUnits = group.Garrison OR defending army's Units). OnBattleComplete sets winner OwnerId via SetOwner. CharacterMover ARMY_COUNT 2→3 (idx2=AI red). Effort ~1-1.5day, MED risk (combat generalization fiddliest).

## 4. WIN/LOSE + SINKS
Capture enemy capital=WIN, lose yours=LOSE (capital already special: CastleTile/HasCastle). OnBattleComplete: conquered group contains other faction's capital → OnGameOver(winnerId). UIManager full-screen VICTORY/DEFEAT + Restart (LoadScene current). No save/load. Sink = recruitment (Food+Mana+People) is primary+sufficient; Keep upkeep stays; DEFER per-unit upkeep unless M-A shows runaway stockpiles. Effort ~0.5day, LOW.

## 5. PLAYTEST (validate FUN not features)
Slice: found→economy→Keep→recruit→occupy 1-2 neutrals (heal+plunder between)→AI expanded in parallel→one real fight vs AI→capture AI capital=Victory / lose=Defeat→Restart. <10min/session. Tester Qs: (1) real decisions felt? (2) AI a threat or scenery? (3) end = triumph or "finally over"? (4) where bored/confused? (5) **start a 2nd match right now?** (the bar). If #5=no at current fidelity → fix loop before any art/AI polish.

## 6. SEQUENCE + CUTS
Order: 1.Recruitment → 2.Payout+heal → [PLAYTEST M-A] → 3.Faction+AI+defence-fix → 4.Win/lose+restart → [PLAYTEST M-B] → 5.Tune from data → only then visuals.
CUT/DEFER: full PlayerState refactor, deterministic Tick, MMO netcode, save/load (gated separate product); fog-of-war, diplomacy, tech trees, multi-AI, 3rd unit type; per-unit upkeep (behind playtest); resource depletion / terrain-in-combat / deep-tier rebalance (post-playtest); separate player-garrison entity (recruit into stationed army); MaxUnitsPerSide UI (soft-cap 6); audio/tutorial/art (frozen until loop proven fun).
TOTAL ~3-4 focused days. Highest risk: §3 combat generalization. Defence inversion fix is genuinely 3 lines (BattleUnit already honors DefenderDefenceMult).
