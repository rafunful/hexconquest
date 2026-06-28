# R5 Build Plan — Army (1→≤5) + Battle Sprites (≤10) rework

Compile-green plan (planner, 2026-06-28). Target model: `P_CORE_R5_DESIGN.md` "Playtest-2
RESOLVED MODEL (2026-06-28b)". Branch `refactor/realm-sim`. **No save/serialization exists** in
Assets/Scripts (confirmed) → array resizes / new fields carry zero migration risk.

**Key reconciliation:** `_regimentSlots` (per-army ≤5 *type-regiment* cap, GameManager.cs:82-87)
is a DIFFERENT axis from the new army-count `_armySlots` (1→5). Keep `_regimentSlots` as-is; add
`_armySlots` alongside. Don't conflate.

## (A) Army storage: 2 → ≤5, start 1
- `GameManager.cs:141` `_armies = new ArmyData[2]` → `new ArmyData[MAX_ARMIES]`.
- Add near :80-93:
  ```
  public const int MAX_ARMIES = 5;
  int _armySlots = 1;
  public int ArmySlots => Mathf.Clamp(_armySlots, 1, MAX_ARMIES);
  public void SetArmySlots(int n){ int old=ArmySlots; _armySlots=Mathf.Clamp(n,1,MAX_ARMIES);
      for(int i=old;i<ArmySlots;i++) if(_armies[i]==null) _armies[i]=new ArmyData(i);
      OnArmiesChanged?.Invoke(); }   // research's single injection point; buildings NEVER call this
  ```
- `SpawnStartingArmies` (:547-567): create only `_armies[0]=new ArmyData(0)`, leave ALL armies
  empty + UNPLACED (CurrentTile==null); placement happens on first muster (Part B). Remove the
  spots/SpawnAt(0/1) block.
- `SelectArmy` (:341): guard `if(idx<0||idx>=ArmySlots||_armies[idx]==null) return;`
- Every other `_armies` reader already loops `0.._armies.Length` + null-guards (:345,652,664,1413,
  1424,1436,1480,1739,1754; EnsurePendingArrays :1444 sizes off `_armies.Length`) → auto-correct.

## (B) Spawn in trained settlement's REGION, on a FREE tile
- Thread the Barracks settlement through the muster: add `HexTile trainSettlement` param to
  `RaiseCoroutine` (:1663), pass the chosen settlement from `RaiseArmy`(:1607)/`RecruitMen`(:1659).
- In `RaiseCoroutine`, after men added, before `RefreshParked(idx)` (:1691):
  ```
  if((army.CurrentTile==null || !_mover.IsArmyAlive(idx)) && army.TotalMen>0){
      var tile = FindFreeTileInRegion(trainSettlement?.Group, trainSettlement);
      army.CurrentTile = tile; if(tile!=null) _mover.SpawnAt(idx, tile); }
  ```
- New helper:
  ```
  HexTile FindFreeTileInRegion(TerritoryGroup region, HexTile preferred){
    var occ=new HashSet<HexTile>(); foreach(a in _armies) if(a?.CurrentTile!=null) occ.Add(a.CurrentTile);
    bool Free(h)=> h!=null && h.IsPassable && !h.IsMountain && h.LakeBody==null && !occ.Contains(h);
    if(Free(preferred)) return preferred;
    if(region==null) return preferred;
    HexTile best=null; float bd=MAX; foreach(m in region.Members){ if(!Free(m))continue;
      float d= preferred? dist(m,preferred):0; if(d<bd){bd=d;best=m;} }
    return best ?? preferred; }
  ```
  "Holds units" = another army's CurrentTile. Garrisons live only on UNOWNED territory, trained
  region is owned → no garrison conflict.

## (C) Buildings grant NO army slots
Structurally already true (army count = `_armySlots` only; `ArmyCap`/`ArmyCapBonus` is economy/UI
only, decoupled from recruiting in R5). Cosmetic per design: in `BuildingCatalog.cs` set the
`armyCap` arg to 0 for Barracks (:112-113, `…,1`→`…,0`) and RoyalBarracks (:126-127); update the
"+1 army cap" blurbs. Keep `EnablesRecruit=true`. (Lowers displayed economy ArmyCap by 1/Barracks
— flag for economy auditor.) Do NOT wire any ArmyCapBonus into `_armySlots`.

## (D) Battle: ≤10 dynamic-capacity sprites/side + per-type write-back
**Why current breaks:** today `SpawnUnit` takes the source UnitData BY REFERENCE and combat mutates
`Data.CurrentHP`; write-back is implicit. New sprites are an allocation not 1:1 with a stored
regiment → need EPHEMERAL sprite UnitData + EXPLICIT per-type reconcile.

- `BattleContext.cs`: add `static List<UnitData> AttackerSprites, DefenderSprites;` (reset in
  Reset() :36). Keep `AttackerUnits`/`DefenderUnits` (army.Units / group.Garrison) as the
  write-back source-of-truth (no longer used for spawning).
- Allocation helper (C0=50, MAX_SPRITES=10):
  ```
  List<UnitData> BuildBattleSprites(List<UnitData> regiments){
    typeMen[t]=Σ living r.Men of type t; typeProto[t]=first living reg of type t; if empty return [];
    desired[t]=ceil(typeMen[t]/C0); total=Σdesired;
    if(total<=10) slots=desired;
    else { totalMen=ΣtypeMen; foreach t: raw=typeMen[t]/totalMen*10;
           slots[t]=clamp(floor(raw),1,typeMen[t]); frac[t]=raw-floor(raw);
           diff=10-Σslots;
           while(diff>0){ t=argmax frac among slots[t]<typeMen[t]; slots[t]++; frac[t]=-1; diff--; }
           while(diff<0){ t=argmax slots among slots[t]>1; slots[t]--; diff++; } }
    sprites=[]; foreach t: n=slots[t]; base=typeMen[t]/n; extra=typeMen[t]%n;
       for i in 0..n-1: men_i=base+(i<extra?1:0); sprites.add(CloneRegiment(typeProto[t],men_i));
    return sprites; }
  CloneRegiment(proto,men){ var u=new UnitData(proto.Type,1f,men); u.PerManHP=proto.PerManHP;  // preserves garrison hpMult 1.3
       u.MaxHP=men*u.PerManHP; u.CurrentHP=u.MaxHP; return u; }
  ```
  Preserves every invariant: Men immutable mid-battle, men→HP pool, LiveMen=ceil(CurrentHP/PerManHP)
  attrition, defence-fix mult, RPS CounterMult, men-count label.
- `LaunchBattle` (:1118): after setting AttackerUnits/DefenderUnits, set
  `AttackerSprites=BuildBattleSprites(army.Units); DefenderSprites=BuildBattleSprites(group.Garrison);`
- `BattleManager.SpawnUnits` (:530): spawn from the Sprites lists (drop FilterAlive on the source).
- **Write-back** — `ReconcileSurvivors(source,sprites)`: `surv[type]=Σ ceil(s.CurrentHP/s.PerManHP)`
  over that type's sprites; for each source reg set `Men=surv[type]; MaxHP=Men*PerManHP;
  CurrentHP=MaxHP`; `source.RemoveAll(!IsAlive)`. Call it in `OnBattleComplete` (:1228 attacker,
  :1244 repelled defender) replacing `RecomputeRegimentsFromHP`.
- **REQUIRED plunder fix (D5, easy to miss):** source garrison is no longer mutated mid-battle, so
  `AwardCombatPayout`'s `!IsAlive` sum = 0. Snapshot `originalDefMen=Σ Garrison.Men` BEFORE
  reconcile, `killed=originalDefMen - Σ Garrison.Men` AFTER; pay plunder + captured-pop(ceil(killed/3))
  off `killed`. Reorder won-branch so defender reconcile + killed-capture happens BEFORE payout.

## (E) Ordered compile-green steps
1. CharacterMover `ARMY_COUNT 2→5`; extend `ArmyCharacters`+`ArmyColors` to 5 (reuse Hero/Skeleton/
   Monster folders — only 3 exist; armies 3-4 reuse names or render invisible, no crash).
2. GameManager array→MAX_ARMIES + `_armySlots`/`ArmySlots`/`SetArmySlots` + SelectArmy guard.
3. Lazy spawn-in-region (SpawnStartingArmies start=1, RaiseCoroutine trainSettlement param,
   FindFreeTileInRegion). Test: train army 0 → appears in barracks region on a free tile.
4. UIManager generalization: `_armyBtns`/`_menuArmyBtns`→5, ArmyActive/DimColors→5, the four
   `for(i<2)` loops→`<gm.ArmySlots` (:1351,1653,1697,1765), a0/a1 sums→loop (:285,1253), extend the
   `labels[i]` array to 5.
5. BattleContext sprite-list fields + reset.
6. BuildBattleSprites + CloneRegiment + rewire LaunchBattle/SpawnUnits (do with step 7 same commit).
7. ReconcileSurvivors + OnBattleComplete + plunder-killed-delta fix.
8. BuildingCatalog Barracks/RoyalBarracks armyCap→0 (anytime).
9. Research hook later wires `SetArmySlots`.

## (F) Risks
- **Plunder regression (HIGH):** without the killed-from-delta fix (D5), conquest pays 0.
- **Write-back (HIGH):** clones MUST copy PerManHP (garrison hpMult). Per-sprite ceil-then-sum is
  slightly survivor-favorable vs old single-pool ceil — calibration note for the auditor. Survivors
  fold back at FULL health (minor change from partial-HP carry; acceptable).
- **Allocation edges:** empty side → 0 sprites (assert defender garrison non-empty; attacker gated
  IsAlive). `slots[t]≤typeMen[t]` + diff<0 trim prevent 0-man sprites and land exactly on 10.
  Single-type / men<C0 collapse to 1 sprite — verify.
- **Asset gap (MED):** 5 armies need 5 sprite folders; only Hero/Skeleton/Monster exist.
- **Unplaced army (MED):** army 0 CurrentTile==null until trained; null-guard MoveArmy/OccupyTerritory
  (HUD hidden while no army has men, so guarded in practice).

Files: GameManager.cs, BattleManager.cs, BattleContext.cs, BattleUnit.cs (verify only),
UnitData.cs (clone, no edit), CharacterMover.cs, UIManager.cs, BuildingCatalog.cs, TerritoryGroup.cs (read).
