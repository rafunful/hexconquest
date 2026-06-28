# P-Core R5 — Army, Regiments & Research (design, 2026-06-28)

Status: DESIGN LOCKED (user decisions 2026-06-28), pending build. Source-of-truth for the
army rework + new research subsystem. Backed by deep research (see docs note + AUDIT). All
pacing numbers below marked ⟨calibrate⟩ are first-pass defaults to tune after a playtest.

Research backing (verified, cited): Polytopia/Civ V tie army to settlements/population;
historical sustainable mobilization ~6–10% (Rome, Prussia, Sweden); Heroes III stacks scale
damage linearly with headcount and take top-down attrition; Polytopia-style small research
tree with empire-scaled cost to brake snowballing.

## 1. Army ↔ population (the link)
- **Mobilizable men (hard cap)** = `floor(0.08 × TotalPopulation)`, summed across all owned
  settlements' populations. HARD cap — you cannot field more men than this (no soft-overage).
- These men fill up to **5 regiment slots**.
- Replaces the old `MaxRaisable = min(ArmyCap, 10% pop)` / per-unit ArmyCap count. The old
  ArmyCap (12 + bonuses) is RETIRED as the army limiter; keep/barracks bonuses are repurposed
  (see §2) or dropped.

## 2. Regiments (max 5) + the Research gate
- Player starts with **1 regiment slot** (user 2026-06-28, changed from 2). The **Military**
  research tree (§2b) unlocks slots **2 → 3 → 4 → 5**.
- New **University** building: capital-only, **available at capital tier ≥ 3**, and itself
  **upgradeable (University levels)** — its level gates research depth (extra building slots,
  road tiers, etc.; see §2b). Hosts the whole 3-section research tree.
- **Research timing:** **ALL projects take 5s** for now (placeholder, ⟨calibrate per-node later⟩).
  Pay cost on start; project completes after the timer.
- **Cost:** Gold, **+Mana on higher-tier nodes**.
- **Concurrent research slots:** start with **1** (one project at a time). A tree node unlocks a
  **2nd slot** (research **1 → 2** simultaneously) — see §2b.
- **Speed modifiers (stack):** (a) **Libraries** in other settlements (⟨−15% each, floor −60%⟩);
  (b) a Development **Efficiency** node that cuts research time (§2b). Both reduce the 5s timer.
- **Anti-snowball:** empire-size tax on time/cost, Polytopia-style
  (`effectiveTime = baseTime × (1 + 0.1 × (#settlements − 1))` ⟨calibrate⟩), balancing the speedups.
- Library = new universal building; the capital's **University** is the research host. (Catalog has
  RoyalLibrary (mana); University + Library are NEW.)
- Library = new universal (non-capital-friendly) building; capital's University implies the
  research host. (Check existing catalog — there is RoyalLibrary (mana); University is NEW.)

## 2b. Research Tree — Military / Economy / Development (user 2026-06-28)
Hosted by the **University** (capital, tier ≥ 3). University is **upgradeable**; its **level**
gates how deep each tree can go. Funding = time + Gold (+Mana on higher nodes); Libraries in other
settlements speed research; empire-size tax brakes snowball (§2).

**MILITARY (tech tree — LIGHT, revised per tech-tree research 2026-06-28):** the per-unit-type stat
upgrades are MOVED OFF the main tree (see "Unit Upgrades screen" below) — research flagged a 6×4=24
in-tree node matrix as a mobile bloat/filler trap. The Military tab now holds the **regiment-slot
unlocks** (slots **2 → 3 → 4 → 5** as milestone nodes, gated by University level + prior Military
depth) plus optional light global nodes (e.g. overall logistics/army move). Army starts at **1**
slot. ⟨Still add `Defence` + `MovementSpeed` to `UnitData` — consumed by the Unit Upgrades screen
and battle/travel.⟩

**ECONOMY** —
1. **% increase to resource production** — **a SEPARATE node per resource** (each resource type
   gets its own production-% research node), not one global bonus. (user 2026-06-28)
2. **Builder slots** per **settlement** AND per **development hex** (R3 land hex). RESOLVED
   (user 2026-06-28): hard cap **3**, University-level gated curve: **1 base → 2 at University L1
   → 3 at University L4**. Terminology: user calls these **"builder slots"** (distinct from a
   generic "building") — ⚠️ confirm whether a "builder slot" = total structures a hex can hold,
   or concurrent-construction capacity. This **REVERSES** Builder G's no-limit (`BuildingSlotCap =
   int.MaxValue`) AND caps R3 development hexes (were 7 plots) down to ≤3 usable — confirm that R3
   intent change.

**DEVELOPMENT** — unlocks **projects / special buildings**:
- **Roads** — **5 tiers**; a road can be upgraded to the next tier only if **University level ≥ that
  tier's required level**. Roads give **+unit movement speed** and a **+Gold** bonus.
- **Alliances** — a building for now (placeholder); will enable alliance creation later.
- **Mage** — unlocks building the **Magic Tower**.
- **Market** — unlocks **better market prices**; constructing a Market (/Grand Bazaar) spawns an
  **on-map exchange icon** that a unit enters to **trade resources / buy & sell for Gold**.
- **Efficiency** — a node (tiered ⟨calibrate⟩) that **reduces research time AND building/upgrade
  construction time by %** (stacks with Library research-speed).
- **Research Slot** — a node that unlocks a **2nd concurrent research slot** (1 → 2 projects at once).

**SEPARATE — Unit Upgrades screen (NOT the University tree; user 2026-06-28).** Each of the 6 unit
types has its own small upgrade track for **Damage / HP / Defence / Movement-Speed** (% increases,
tiered). Accessed off the Barracks / army UI; funded by **Gold (+resources)** ⟨decide exact funding⟩.
Preserves per-unit identity without bloating the main tech tree.

### Tech-tree shape (finalized 2026-06-28, research-backed)
- 3 tabs (Military / Economy / Development), each shallow & mostly linear (mobile progressive
  disclosure), ~5–7 nodes per tab, **≤ ~18 total**. One "recommended next" highlight per tab.
- University hosts it (capital, tier 3, upgradeable levels gate depth); Libraries in other
  settlements speed research; cost = time + Gold (+Mana higher), scaled by empire size (anti-snowball,
  Polytopia-style). Sources surfaced: Rise of Kingdoms (2-category mobile split), Polytopia (tiered
  tree + empire-scaled cost), Civ5 (science-building chain), waywardstrategy (anti-snowball),
  game-wisdom (filler-upgrade avoidance). NOTE: deep-research synthesis step failed twice (schema
  bug); this shape is hand-synthesized from the surfaced sources + first-principles.

## 3. Composition — management UX (mobile, no number entry)
- The Army screen shows up to **5 regiment slots**.
- Each slot: **pick 1 of the 6 unit types** (the RPS layer) from a 6-icon row.
- Each slot has **+ / −** to allocate men into it from the shared mobilizable pool, in chunks
  ⟨10% of men-cap per tap⟩ — the player decides which regiments are big; **no typing counts**.
- Total allocated men ≤ mobilizable cap (hard). A default "fill evenly" is applied when a slot's
  type is first set.
- Battered regiments **refill/merge** at a settlement (restore men up to the cap).

## 4. Battle — Heroes-III stacks (≤5 sprites/side)
- Each unit type has per-MAN base stats `hpMan(t)`, `dmgMan(t)`, range (melee/ranged), and the
  existing 6×6 RPS `CounterMult`. ⟨Start from current UnitData per-unit stats as per-man; calibrate.⟩
- Regiment: **HP pool = liveMen × hpMan(t)**; **damage per hit = liveMen × dmgMan(t) × RPS(att→def)**.
- Attrition: incoming damage drains HP; `liveMen = ceil(currentHP / hpMan(t))`; damage falls as men
  die (linear). Regiment destroyed at 0 men. (Whole-men top-down casualties.)
- **Scale-invariant duration:** because HP and DPS both scale with men, a 50k-vs-50k fight resolves
  in ~the same wall-clock as 250-vs-250 — big armies don't slow the game.
- **Defenders:** neutral region garrisons expressed in the SAME regiment math — a region's garrison
  strength → up to 5 regiments sized by region ⟨base garrison men by territory tier/biome, calibrate⟩.

## 5. Locked decisions (2026-06-28)
- Mobilization rate: **8%**, **hard cap**.
- Max regiments: **5**. Start **1**; +1 each via the **Military** research tree.
- University: capital, unlocks at capital **tier 3**, **upgradeable (levels)**; hosts a **3-section
  tree (Military / Economy / Development)** — see §2b. Libraries in other settlements speed research.
- Research cost: **time + Gold**, with **Mana** on higher nodes.
- Builder slots (settlement & development hex): **research-gated, hard max 3** — **1 base → 2 at
  University L1 → 3 at University L4**. Reverses Builder G's no-limit; caps R3 dev hexes to ≤3.
- Resource-production %: **separate research node per resource**.
- Roads: tier N hard-capped by University level ≥ N (user-confirmed).
- Tech-tree shape **FINALIZED** (2026-06-28): 3 shallow tabs (≤~18 nodes); per-unit stat upgrades
  moved to a SEPARATE Unit Upgrades screen (off-tree); Economy keeps **one production node per
  resource**; Military tab = regiment-slot unlocks (1→5); Development = project unlocks.
- Research mechanics (user 2026-06-28): **all projects 5s** (placeholder); **start with 1 research
  slot**, a node unlocks a **2nd** (research 2 at once); a Development **Efficiency** node reduces
  **research + building/upgrade times** by %.
- **Mages (user 2026-06-28):** keep a **SEPARATE gate** — a mage regiment costs **Mana** and draws
  from **MagePop** (its own cap) ON TOP of counting toward the 8% men cap. Preserves Mana as a sink;
  ties to the Development-tree Magic Tower unlock.

## Playtest 2 feedback (2026-06-28) — TODO
- **Resource numbers:** click a value to TOGGLE comma-form ("12,000") ↔ abbreviated ("12k"). [UI]
- **Army spawn:** must NOT spawn on a tile already holding units (no stacking); must spawn in the
  REGION/territory it was trained in (not adjacent-to-capital). [GameManager]
- **Army HUD/functions:** Move/Camp/Occupy buttons still show with no army → hide them (gate on
  having an army). **Move the army action HUD to the LEFT + restyle** (research a better look).
- **Armies vs research:** Royal Barracks must NOT grant +1 army/regiment slot. Building a Barracks =
  **1 army only**; EXTRA armies come ONLY from research. ⚠️ CLARIFY "army" vs "regiment slot".
- **Recruit UI:** show **% of units** alongside men; allow **manual entry of % OR total men**
  (text field, not just slider); allow **disbanding** units in the menu.
- **Battle sprites:** training one type shows only ONE sprite; want **each sprite = a unit type with
  a men CAPACITY** (big/multi-type armies → multiple sprites). See §8 analysis.
- **Don't tell the user to watch the Unity console** (not Unity-literate this session) — verify via
  MCP/logs myself.
- **General:** where relevant, RESEARCH better / more-intuitive / better-looking UX for UI/HUD.
- MCP: `UnityMCP` (CoplayDev mcp-for-unity) registered + connected; tools load after a Claude restart.

## Playtest-2 RESOLVED MODEL (2026-06-28b) — supersedes the ≤5-regiment-slot idea
**Armies (map layer):** an ARMY = a map token (move/camp/occupy). Start with **1**; **research
unlocks up to 5 armies** (a `SetArmySlots` hook, research-driven). Buildings — incl. Barracks &
Royal Barracks — grant **NO** army slots (Royal Barracks ArmyCapBonus → 0). Each army has its own
per-type men composition (recruit UI trains into the selected army). An army appears in the
**REGION where it was trained**, on a **FREE tile** — never stacks on a tile already holding units.
**Battle sprites — ≤10/side, dynamic capacity (solves overflow):** group the fighting army's men by
type. Base capacity C0 ≈ 50 men/sprite → per type `ceil(menType/C0)` sprites. If total ≤ 10, render
literally (type under cap = 1 sprite, over = more). If total would exceed 10, allocate exactly **10**
sprite slots across types **proportional to men** (largest-remainder; each type with men ≥1 sprite),
split each type's men evenly across its sprites → capacity scales, field never exceeds 10. Each
sprite labeled with its men. Post-battle: sum surviving men **per type** back into the army (battle
is a VIEW; sprites no longer map 1:1 to a stored UnitData, so fold casualties back per type). Same
treatment for defender garrison. NOTE: this replaces "≤5 regiment slots within one army" — now it's
**≤5 ARMIES**, battle shows **≤10 capacity-sprites**.

## 7. Build blueprint (planner, 2026-06-28) — CORE is research-independent, building now
**Approach: make `UnitData` BE a regiment.** Add `int Men`; HP/Attack become a per-man pool ×Men, so
`ArmyData.Units` (≤5) IS the regiment list and battle spawns ≤5 sprites/side automatically — no new
type, by-reference HP write-back preserved. New stats: **`Defence`** (was only a battle mult) and
**`MapMoveSpeed`** (separate from arena `MoveSpeed`; pathing untouched). Per-man base = current
per-unit stats, so **Men=1 ⇒ numerically identical to today** (the per-step safety invariant).
7 compile-green steps: (0) add Defence/MapMoveSpeed + per-man stat helpers; (1) add `Men=1`;
(2) battle scales damage by liveMen + folds in Defence, attrition = ceil(HP/hpMan) top-down;
(3) `MobilizableMen = floor(0.08×TotalPop)` HARD cap + `RegimentSlots` injection point (starts 1,
research drives later) — keep `ArmyCap` computed for economy/UI but decoupled from recruiting;
(4) regiment recruitment/composition (default fill-even), disband by men; (5) garrison → ≤5 sized
regiments + switch payout/counts from entries→men; (6) MapMoveSpeed → travel time; (7) upkeep×Men,
heal/UI polish. Risks: keep `Men` immutable mid-battle (recompute after); don't delete ArmyCap;
no save migration risk (no serialization). The +/- composition UI + University/research layer are
SEPARATE later phases (wait for tech-tree research + sign-off).
- Composition: **one type per regiment**, men allocated by **+/−** from the mobilizable pool.
- Stacks: Heroes-III linear scaling + top-down attrition.

## 6. Build plan (agent team, after R5 sign-off + current UI builder/audit land)
1. Data/research subsystem: University + Library buildings (catalog), research state machine
   (projects, timers, library speed, empire-size tax), slot-unlock state. (GameManager + catalog)
2. Army model: mobilizable-men cap (8%), regiment slots, composition (type + men allocation),
   replace MaxRaisable/ArmyCap limiter. (GameManager + RealmSim where pop is owned)
3. Battle rework: regiment BattleUnits (≤5/side), per-man stats, men→HP/damage, top-down attrition.
   (BattleManager + BattleUnit + UnitData — the combat code, currently untouched.)
4. UI: Army screen (5 slots, type picker, +/- allocation), University/research panel, regiment
   battle HUD. (UIManager + new panels)
5. Auditors: economy/equivalence + battle correctness + mobile-UX pass.
