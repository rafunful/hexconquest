# P-Core R4 — Recruitment + Units + Combat Economy (design, 2026-06-24)

Grounds the FIXED R4 spec (P_CORE_DESIGN §ARMY + P_CORE_BUILD_PLAN R4 — authoritative, do NOT
reinvent) in current code, + research tuning (CORRECTED for the real economy). Fights = existing
static neutral garrisons; NO AI, NO win/lose (user-confirmed). This closes the core loop:
recruit → attack garrison → plunder + captured pop → heal → recruit again.

## ⚠️ RESOURCE MAPPING CORRECTION (research was stale)
Economy is 5 resources (R0): Food, Wood, Stone, **Gold** (money), **Mana** (magic). The researcher
assumed old "money=Mana" — WRONG. Apply: its "gold/money" → **Gold**; **Mage recruit cost → Mana**
(magic) so Mana finally has a CONSUMER (fixes the R2/R3 "Mana has no sink" flag). MagePop = separate
mage-population pool.

## FIXED RULES (from P_CORE_DESIGN — keep)
- 6 unit types: Swordsman, Spearman, Archer, Knight, Siege, Mage. Per-type stats + upkeep + 6×6 RPS.
- Recruitment barksacks-gated, 5s, via an ARMY-MANAGEMENT MENU: pick type + count, raise near a
  listed settlement (capital + military settlements w/ Barracks). Shows RAISED / MAX. DISBAND per-army
  or evenly. Double-click a settlement in the menu → camera focuses it.
- Army raisable = **10% of human population** (KEEP — user's stated number; do NOT change to 15%).
  ArmyCap (base 12 + Keep/Capital/Smithy/Barracks bonuses) = realm-total cap; per-army soft-cap 6.
- Mages SPECIAL: from MagePop pool; recruiting a mage consumes MagePop; mage cap = 40% of MagePop.
  **MagePop = floor(HumanPop / 100)** (TUNING fix: spec said /1000 → 0 mages at prototype pop scale;
  flag as tuning, revisit at playtest).
- Founding spawns NO army (remove the 2 start armies); player raises manually after a Barracks.
- Heal-on-station: idle army on an owned settled hex heals each tick (Apothecary boosts rate).
- Combat payout on win: plunder (resources) + captured population.
- Raised units count in population but contribute NO economy modifiers; have upkeep (Food + Gold).

## TUNED TABLES (research, resource-corrected; tune at playtest)
### Unit stats (HP / Atk / Range / Cooldown / Speed)
- Swordsman 150/25/2.2/0.85/3.2 (KEEP shipped) — frontline
- Spearman  170/20/2.5/1.0/2.8 — tanky anti-cavalry
- Archer    90/35/8.5/1.3/2.5 (KEEP shipped) — ranged DPS
- Knight    130/45/2.2/0.8/5.0 — fast burst
- Siege     120/70/10/2.5/1.5 — slow ranged nuke, weak in melee
- Mage      70/50/7/2.0/2.5 — glass AoE, from MagePop

### RPS CounterMult (attacker row → vs defender col): strong 1.5, weak 0.66, else 1.0
```
          Sword Spear Archer Knight Siege Mage
Sword      1.0  1.5   0.66   0.66   0.66  1.0
Spear      0.66 1.0   0.66   1.5    1.0   0.66
Archer     1.0  1.5   1.0    0.66   1.5   1.0
Knight     1.0  0.66  1.5    1.0    1.5   1.5
Siege      1.5  1.5   0.66   0.66   1.0   1.0
Mage       1.5  1.5   1.0    0.66   1.0   1.0
```
Applied in BattleUnit at damage: dmg *= CounterMult[attacker.Type, target.Type]. (6×6 const table.)

### Upkeep per unit/tick (Food, Gold)
Sword 1/0 · Spear 1/0 · Archer 1/1 · Knight 2/2 · Siege 0/3 · Mage 0/3. (Charged in Tick; bodies eat
food, elites/machines/mages cost gold.)

### Recruit cost (Food/Wood/Stone/Gold/Mana + pop), 5s build
- Sword  15/15/0/0/0  +1 pop
- Spear  10/20/0/0/0  +1 pop
- Archer 10/25/0/0/0  +1 pop
- Knight 30/20/0/20/0 +2 pop
- Siege  0/40/40/30/0 +1 pop
- Mage   0/0/0/0/60   +1 MagePop  (Mana cost → Mana sink)
Disband returns 50% pop (or MagePop for mages) + removes upkeep.

### Combat payout (defeat garrison; N = defeated count)
Per defeated unit: +6 Gold, +4 Food, +6 Wood. One-time clear bonus +25 Gold. Captured pop =
ceil(N/3) → added to nearest owned settlement's pool, clamped to free housing. (≈1 recruit per 2-3
kills; static finite garrisons cap snowball.)

## INTEGRATION MAP (current code)
- **UnitData.cs:** extend `UnitType` 2→6; stats switch (keep Sword/Archer); ADD `UpkeepFood`,
  `UpkeepGold` per type; ADD static `CounterMult(attacker,target)` 6×6 table.
- **BattleUnit.cs:** at damage application (DoAttack melee + FireArrow ranged; incoming at TakeDamage
  ~:332) multiply outgoing damage by `UnitData.CounterMult(self.Type, target.Type)`. Keep the existing
  Attacker/DefenderDefenceMult building bonuses.
- **GameManager.cs:** 
  - Population: derive `MagePop = floor(People/100)` + `MagePopUsed` (consumed by mages); expose for UI.
  - Recruitment: `CanRecruit(settlement,type,count)` (Barracks present, TotalUnits < ArmyCap, per-army
    ≤6, MaxRaisable=floor(People*0.10) not exceeded, MagePop for mages, affordable, People available),
    `RaiseArmy(settlement,type,count)` (spend, 5s coroutine, add UnitData to that settlement's parked
    army or a chosen army), `DisbandFromArmy(army,type,count)` + `DisbandEven(count)`.
  - Upkeep: in Tick sum army Food+Gold upkeep, charge (extends existing keep-upkeep/B1 logic).
  - Heal: in Tick, idle army on owned settled hex → each unit +X% MaxHP (Apothecary boosts).
  - Payout: in the LaunchBattle on-complete WON branch, apply plunder + captured pop (use
    BattleContext.DefenderUnits defeated count).
  - Remove starting-army spawn (founding spawns none).
- **CharacterMover.cs:** ARMY_COUNT stays (armies exist as movers) but START EMPTY (no units) until
  raised; don't auto-spawn units at founding. (Confirm how armies map to movers; keep 2 mover slots.)
- **UIManager.cs:** NEW army-management menu panel (raise: settlement list + type picker + count +
  RAISED/MAX + Raise button w/ 5s; disband: per-army + even; double-click settlement → FocusHex).
  Barracks/RoyalBarracks gates the raise option. Reuse procedural UI helpers + PopIn.
- **BattleManager.cs:** no rule change needed; it already resolves and calls back. RPS lives in BattleUnit.

## DEFER (note): AI opponent, win/lose, heroes/tech/forge (later); per-unit battlefield AoE for
Siege/Mage can be simple single-target now (note as simplification). Tuning = playtest.

## PROCESS: this is partly FIXED (P_CORE specs) — build to them, audit AGAINST them, reuse existing
combat/army/economy code; do NOT reinvent. Verify fast-harness + ground-truth; live play-through the loop.
