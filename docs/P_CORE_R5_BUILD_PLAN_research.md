# R5 Build Plan — Research Layer (University + research engine + 3-tab tech tree + wiring)

Compile-green plan (planner, 2026-06-28). Branch `refactor/realm-sim`. Implements TODO #4 of
`docs/SESSION_RESUME_2026-06-28.md` against the **"RESOLVED DESIGN MODELS"** there (which OVERRIDE
`P_CORE_R5_DESIGN.md` where they conflict). **No save/serialization exists** in Assets/Scripts
(confirmed) → all new state is in-memory and array resizes carry **zero migration risk**.

---

## ★ USER DECISIONS (RESOLVED 2026-06-28b) — THESE OVERRIDE THE "OPEN DECISIONS" DEFAULTS BELOW
- **(a) "Builder slot" = CONCURRENT BUILDS, not total-held.** Do NOT reverse `HexTile.BuildingSlotCap`
  (it STAYS `int.MaxValue`). Instead add a realm-wide **concurrent-construction limit** that the
  Economy tree raises **1 → 2 (UniL1) → 3 (UniL4)**: at most N buildings/structures may be under
  construction at once across the whole realm; further build orders are blocked with a "build slots
  full" reason (or queued). **R3 develop-hex plots KEEP all 7** — no plot nerf. Wire the limiter into
  the build/upgrade START path (GameManager building + structure coroutines), NOT into hex capacity.
- **(b) MILITARY = 4 linear nodes** → army slots 2/3/4/5, gated at University **L1/L2/L3/L4** + prior node.
- **(c) EMPIRE TAX = GENTLE:** research cost ×`(1 + 0.05×(ownedSettlements − 1))`, clamped **[1×, 2×]**,
  applied to Gold, Mana AND time.
- **(d) DEVELOPMENT = BUILD EVERYTHING FULLY now:** Efficiency + 2nd-research-slot + Mage→Magic-Tower
  + **5-tier Roads with on-map move/gold effects** + **Alliances building** + **Market with the on-map
  exchange icon**. (Largest scope — not stubbed.)
- **(e) Unit Upgrades screen = OUT OF SCOPE** (separate TODO #5).

---

## 0. RECONCILIATION NOTE — army slots vs regiment slots (READ FIRST)

`P_CORE_R5_DESIGN.md` §2b (older) says the **Military** tree unlocks per-army **regiment** slots
(`SetRegimentSlots`, the ≤5 *type-regiment* cap inside ONE army). The **resume doc's RESOLVED MODEL
(authoritative)** supersedes this: the Military tree unlocks **ARMY tokens** (1→5) via
**`GameManager.SetArmySlots(int)`** (GameManager.cs:98, the hook built this session).

**This plan follows the RESUME DOC.** Concretely:
- Military research nodes call **`SetArmySlots`** ONLY. They never touch `SetRegimentSlots`.
- `_regimentSlots` / `SetRegimentSlots` (GameManager.cs:83-87) stay at their start value **1** and
  are **out of scope** for this plan (a separate axis — the per-army type cap). Do not conflate.
- Buildings already grant zero army slots (army count = `_armySlots` only). Research is the SOLE
  caller of `SetArmySlots`. This invariant was audited PASS in TODO #1.

---

## 1. WHAT EXISTS TO BUILD ON (verified anchors)

- **`GameManager.SetArmySlots(int)`** — GameManager.cs:98. Clamps 1..5, materialises empty unplaced
  armies, fires `OnArmiesChanged`. The Military injection point. ✅ already built.
- **`HexTile.BuildingSlotCap => int.MaxValue`** — HexTile.cs:138. The locked-items batch removed the
  cap; enforcement was dropped in `GameManager.CanBuildBuilding` (GameManager.cs:730 comment). This
  plan REVERSES it to a research/University-level curve **1 → 2 (uni L1) → 3 (uni L4)**.
- **`BuildingCatalog`** — the `B(...)` table (BuildingCatalog.cs:66-146). `RoyalLibrary` exists
  (capital-only, +1 mana, STUB). **University + Library are NEW.** Buildings render in the settlement
  panel automatically via `UIManager.AddBuildingsSection` (UIManager.cs:958) — no UI work to *list*
  them. `AvailableFor(SettleKind)` (BuildingCatalog.cs:206) gates capital-only vs universal, but has
  **no per-building TIER gate** today → we add one for University (capital tier ≥ 3).
- **`RealmSim.Tick()`** — RealmSim.cs:175. Production is `Resource += RoundUp(base * occupancy)`
  (lines 184-187) + flat extractor yields (lines 221-225). This is where per-resource production-%
  multipliers hook in. RealmSim is render-free (constructed with `IRealmQuery`); we feed it plain
  fields, not new dependencies.
- **`GameManager.IncomeCoroutine`** — GameManager.cs:1977 (`WaitForSeconds(5f)` → `_sim.Tick()`).
  The economy cadence. Research timers are a SEPARATE, frame-based coroutine (below).
- **Travel speed hooks** — `SEC_PER_HEX = 0.45f` (GameManager.cs:1010), `ArmySecsPerHex(army)` (1012)
  and `EstimateTravelSeconds` (1002). Roads (+move) scale these.
- **Build-time** lives in `BuildingCatalog.B(...)` (`BuildSeconds` = 3s new / 5s upgrade,
  BuildingCatalog.cs:178) and is consumed by `BuildingConstructionCoroutine` (GameManager.cs:772) /
  `SettlementBuildCoroutine` / `StructureConstructionCoroutine`. Efficiency (−build-time %) multiplies
  the seconds where the coroutine is STARTED.
- **UI toolkit** — `ParchmentTheme` (palette/fonts/StylePanel/AddKeyline) + UIManager helpers
  `NewPanel` (2425), `NewTxt` (2458), `NewBtn` (2482, auto parchment accent), `MakeScroll` (1644),
  `MakeSlider` (2306), `AddCollapseHeader` (~1122). Command-strip pattern at `BuildArmyHUD`
  (UIManager.cs:1673). The tech-tree UI is built code-side in this exact idiom (paper + ink keyline,
  Cinzel titles, EB Garamond body — NOT the over-thick ornate hero frame).

---

## 2. NEW STATE (all in-memory; no persistence)

Two new pure-data files (no Unity runtime types beyond `Mathf`, mirroring RealmSim/BuildingCatalog):

### `ResearchCatalog.cs` — the static node table
```
public enum ResearchTab : byte { Military, Economy, Development }
public enum ResearchEffect : byte {
    ArmySlots,        // payload = target army count (2..5)  -> SetArmySlots
    ProdPercent,      // payload = resource index 0..5; pct in EffectPct -> RealmSim.ProdMult[r]
    ResearchSlot,     // unlocks 2nd concurrent slot
    Efficiency,       // EffectPct cut to research + build/upgrade time (tiered, stacks)
    Roads,            // payload = road tier 1..5 -> RoadTier (move + gold)
    UnlockBuilding,   // payload = BuildingKind (MagicTower / Alliances / Market-improve)
    MarketPrices,     // better exchange rates (flag)
}
public struct ResearchNodeDef {
    public string Id, DisplayName, ShortTag, Description;
    public ResearchTab  Tab;
    public ResearchEffect Effect;
    public int   Payload;          // army count / resource idx / road tier / (int)BuildingKind
    public float EffectPct;        // production %, efficiency %, etc.
    public int   CostGold, CostMana;
    public byte  UniLevelReq;      // min University level to RESEARCH this node
    public string PrereqId;        // node that must be researched first ("" = none)
}
public static class ResearchCatalog { /* B(...)-style table + ByTab(), Get(id), All */ }
```

### `ResearchState.cs` — the live progress object (one instance, owned by GameManager)
```
public class ResearchState {
    public HashSet<string> Done = new();                 // researched node ids
    public class Active { public string Id; public float Remaining, Total; }
    public List<Active> InProgress = new();              // length <= ResearchSlots
    public int   ResearchSlots = 1;                      // raised to 2 by the ResearchSlot node
    public int   RoadTier;                               // 0..5
    public float EfficiencyPct;                          // Σ efficiency cuts (clamped)
    public bool  IsDone(string id) => Done.Contains(id);
    public bool  IsActive(string id) => InProgress.Exists(a => a.Id == id);
}
```
No serialization — these live and die with the session, exactly like `_armySlots`. **State this in
the PR note: array/state additions are migration-free because nothing is saved.**

---

## 3. THE NODE TABLE (≤18 nodes, 3 shallow tabs)

Costs/pcts are `⟨calibrate⟩` first-pass; all timers are the placeholder **5s base** (then scaled by
empire-tax / libraries / efficiency). `UniLvl` = University level required.

**MILITARY (4 nodes — army-slot unlocks; gating = OPEN DECISION (b), default shown):**
| id | name | effect | UniLvl | prereq | cost |
|----|------|--------|--------|--------|------|
| mil_army2 | Standing Army | SetArmySlots(2) | 1 | — | 150G |
| mil_army3 | War Host | SetArmySlots(3) | 2 | mil_army2 | 300G 40M |
| mil_army4 | Grand Host | SetArmySlots(4) | 3 | mil_army3 | 500G 100M |
| mil_army5 | Imperial Host | SetArmySlots(5) | 4 | mil_army4 | 800G 200M |

**ECONOMY (6 nodes — one production node per resource + 2nd research slot):**
| id | name | effect | UniLvl | prereq | cost |
|----|------|--------|--------|--------|------|
| eco_food | Irrigation | ProdPercent(Food,+25%) | 1 | — | 120G |
| eco_wood | Forestry | ProdPercent(Wood,+25%) | 1 | — | 120G |
| eco_stone| Quarrying | ProdPercent(Stone,+25%) | 2 | — | 160G |
| eco_gold | Coinage | ProdPercent(Gold,+25%) | 2 | — | 200G |
| eco_mana | Attunement | ProdPercent(Mana,+25%) | 3 | — | 200G 60M |
| eco_slot | Scholars' Wing | ResearchSlot (1→2) | 3 | — | 400G 80M |

(Metal production node optional — Metal is produced but unspent today, resume "known nits". Add
`eco_metal` only if Metal becomes a cost. Keeps us at ≤18.)

**Builder slots** are NOT nodes — they follow the University LEVEL curve directly
(`1 base → 2 at uni L1 → 3 at uni L4`, §4.D). This matches §2b's "University-level gated curve."
(Node-vs-curve is OPEN DECISION (a)/(b) — default = curve.)

**DEVELOPMENT (6 nodes — projects; default = STUB the heavy ones, OPEN DECISION (d)):**
| id | name | effect | UniLvl | prereq | cost |
|----|------|--------|--------|--------|------|
| dev_eff | Efficiency | Efficiency(−15%) | 1 | — | 200G |
| dev_road1 | Roads | Roads(tier 1) | 1 | — | 150G |
| dev_road2 | Paved Roads | Roads(tier 2) | 2 | dev_road1 | 300G |
| dev_mage | Arcane Order | UnlockBuilding(MagicTower) | 2 | — | 250G 80M |
| dev_market| Trade Charter | MarketPrices + UnlockBuilding(Market improve) | 2 | — | 250G |
| dev_alliance | Embassy | UnlockBuilding(Alliances) STUB | 3 | — | 300G |

Roads tiers 3-5 (`dev_road3..5`, uni L3/L4/L5) are table rows added only if DEVELOPMENT ships fully
(OPEN DECISION (d)). Default ships tiers 1-2 + stubs the rest, staying ≤18 total.

---

## 4. RESEARCH ENGINE (where each mechanic lives)

### 4.A Timer tick — a NEW frame-based coroutine (render-free logic)
Mirror the building-construction pattern, but ONE loop covering all active slots:
```
// GameManager, started in the same place as IncomeCoroutine (~:301)
IEnumerator ResearchCoroutine() {
    while (true) {
        yield return null;                       // per-frame, like BuildingConstructionCoroutine
        if (!GameplayEnabled || _research.InProgress.Count == 0) continue;
        for (int i = _research.InProgress.Count - 1; i >= 0; i--) {
            var a = _research.InProgress[i];
            a.Remaining -= Time.deltaTime;
            if (a.Remaining <= 0f) { CompleteResearch(a.Id); _research.InProgress.RemoveAt(i); }
        }
        OnResearchChanged?.Invoke();             // UI refresh (throttle: only fire on completion if noisy)
    }
}
```
Rationale: cohabiting with IncomeCoroutine's 5s cadence would make a 5s research feel laggy and
couple two unrelated clocks. A dedicated per-frame loop keeps the sim decoupled and the logic
render-free (only `Time.deltaTime` + an event). Cost paid up front in `StartResearch`.

### 4.B Start / cost / empire-tax / library-speed / efficiency
```
public bool CanResearch(string id) {
    var n = ResearchCatalog.Get(id);
    if (_research.IsDone(id) || _research.IsActive(id)) return false;
    if (_research.InProgress.Count >= _research.ResearchSlots) return false;
    if (UniversityLevel < n.UniLevelReq) return false;
    if (n.PrereqId != "" && !_research.IsDone(n.PrereqId)) return false;
    return Gold >= ScaledGold(n) && Mana >= ScaledMana(n);
}
public void StartResearch(string id) {
    if (!CanResearch(id)) return;
    var n = ResearchCatalog.Get(id);
    Gold -= ScaledGold(n); Mana -= ScaledMana(n);
    OnResourcesChanged?.Invoke(Food,Wood,Stone,Gold,Mana);
    _research.InProgress.Add(new ResearchState.Active{ Id=id, Total=EffectiveSecs(n), Remaining=EffectiveSecs(n) });
    OnResearchChanged?.Invoke();
}
```
- **Empire-size tax** (anti-snowball) — OPEN DECISION (c), default:
  `tax = 1 + 0.10 * (OwnedSettlementCount - 1)`, clamped `[1, 3]`.
  `ScaledGold = ceil(CostGold * tax)`, `ScaledMana = ceil(CostMana * tax)`,
  and it scales TIME too: `taxedSecs = 5f * tax`.
- **Library speed-up**: `libMult = clamp(1 - 0.15 * LibraryCount, 0.40, 1)` (−15% each, floor −60%).
  Count Libraries across owned built settlements (a `CountBuildings(BuildingKind.Library)` walk).
- **Efficiency** (Development node): `effMult = clamp(1 - _research.EfficiencyPct, 0.40, 1)`.
- `EffectiveSecs(n) = max(0.5f, 5f * tax * libMult * effMult)`.
  (Empire-tax raises time; libraries + efficiency cut it — they balance, per design.)
- `OwnedSettlementCount` = walk owned tiles where `SettleState==Built` (reuse the RealmSim pattern, or
  expose a cheap GameManager counter updated on found/abandon).

### 4.C CompleteResearch — the EFFECT DISPATCH (the wiring spine)
```
void CompleteResearch(string id) {
    var n = ResearchCatalog.Get(id);
    _research.Done.Add(id);
    switch (n.Effect) {
      case ResearchEffect.ArmySlots:    SetArmySlots(n.Payload); break;          // Military
      case ResearchEffect.ProdPercent:  _sim.ProdMult[n.Payload] += n.EffectPct; break; // Economy
      case ResearchEffect.ResearchSlot: _research.ResearchSlots = 2; break;
      case ResearchEffect.Efficiency:   _research.EfficiencyPct += n.EffectPct;
                                        RecomputeBuildTimeMult(); break;
      case ResearchEffect.Roads:        _research.RoadTier = Mathf.Max(_research.RoadTier, n.Payload);
                                        _sim.RoadGoldBonus = RoadGoldFor(_research.RoadTier); break;
      case ResearchEffect.UnlockBuilding: _unlockedBuildings.Add((BuildingKind)n.Payload); break;
      case ResearchEffect.MarketPrices: _betterMarket = true; break;
    }
    _sim.Recompute(CapitalFounded, CastleTile);   // refresh econ-affecting effects immediately
    OnResearchChanged?.Invoke();
}
```
This is the single place every existing system is touched. Every effect routes to one already-built
or trivially-added hook — no scattered wiring.

### 4.D University level → builder-slot curve + research depth
- `UniversityLevel` = level of the `University` building on the CAPITAL tile (0 if not built):
  `CastleTile?.GetBuilding(BuildingKind.University)?.Level ?? 0` (only if `State==Built`).
- **Builder slots** (REVERSES `BuildingSlotCap`):
  `public int BuilderSlots => 1 + (UniversityLevel >= 1 ? 1 : 0) + (UniversityLevel >= 4 ? 1 : 0);`
  (clamped ≤ 3). Enforced in `CanBuildBuilding` and the R3 plot-build gate (§5.5).
- University level also gates which research nodes are available (the `UniLevelReq` check in 4.B).

---

## 5. ORDERED, COMPILE-GREEN STEPS

> Each step compiles & runs on its own. Earlier steps add inert data/UI; later steps light up effects.

**Step 1 — Catalog: University + Library (+ stub kinds).** `BuildingCatalog.cs`.
- Add enum members to `BuildingKind` (BuildingCatalog.cs:17): `University`, `Library`, `MagicTower`
  (and reuse the existing `Embassy` stub for Alliances; `Market` already exists). Keep `None=255`.
- Add to `Universal[]`: `Library` (and `MagicTower` once unlock-gated — see step 6). Add to
  `CapitalOnly[]`: `University`.
- Add `B(...)` rows: **University** (capital-only, upgradeable maxL4: levels gate research depth +
  builder curve + road tiers; cost rising in Gold+Stone+Mana; small Mana/tick like a library);
  **Library** (universal, maxL1-2, cheap, +1 mana/tick + flags it as a research-speed building —
  no modifier field needed, the speed-up is counted by `CountBuildings`). Add `MagicTower` row
  (Mana/tick) but DON'T list it in `AvailableFor` output until unlocked (step 6 gate).
- **Tier gate**: University is capital-only AND needs capital tier ≥ 3. `AvailableFor` can't express
  a tier gate, so add the gate in `GameManager.CanBuildBuilding` (§5.2). Compiles; University simply
  won't appear until step 2 adds the gate (until then it lists at any capital tier — harmless).

**Step 2 — University tier-3 gate + level cap.** `GameManager.cs` `CanBuildBuilding` (:720).
- After the `offered` check, add: `if (kind==BuildingKind.University && hex.SettleTier < 3) return false;`
- University upgrade already works via the generic `CanUpgradeBuilding` (level ≤ SettleTier, capped at
  `MaxLevel`). Confirm `MaxLevel(University)` = 4 so levels 1-4 are reachable at capital tier 4+.
- Test: capital tier <3 → no University offered; tier ≥3 → buildable; upgradeable to L4.

**Step 3 — Research data model.** New files `ResearchCatalog.cs` + `ResearchState.cs` (§2/§3).
Pure data, no engine refs. Compiles standalone; nothing calls it yet.

**Step 4 — RealmSim hooks.** `RealmSim.cs`.
- Add public fields: `public float[] ProdMult = {1f,1f,1f,1f,1f,1f};` (Food,Wood,Stone,Gold,Mana,Metal)
  and `public int RoadGoldBonus;`.
- In `Tick()` apply per-resource mult to BOTH settlement (lines 184-187) and flat (lines 221-225)
  yields, e.g. `Food += RoundUp(a.BaseFood * occupancy * ProdMult[0]); ... Food += RoundUp(a.FlatFood * ProdMult[0]);`
  (Wood's only source is FlatWood → the Wood node must multiply FlatWood.)
- Add `Gold += RoadGoldBonus;` near the gold line (flat road income).
- Defaults (all 1.0 / 0) make this a **no-op until research sets them** → byte-identical economy at
  step 4. Compiles & behaviourally inert.

**Step 5 — Reverse `BuildingSlotCap` → BuilderSlots curve.** `GameManager.cs` + `HexTile.cs`.
- Add `UniversityLevel` + `BuilderSlots` properties (§4.D) to GameManager.
- `CanBuildBuilding` (:730): re-introduce the count gate —
  `if (hex.BuildingCount >= BuilderSlots) return false;` (replaces the removed cap).
- R3 plot build gate: in the plot-structure build path (`ManagePlots` / `CanBuildStructure`,
  GameManager.cs ~:800-870) add `if (hex.BuiltStructureCount >= BuilderSlots) return false;` (caps R3
  dev hexes to ≤3 — confirm this R3 intent change, it was 7 plots; flag in RISKS).
- `HexTile.BuildingSlotCap` (:138): leave the symbol (UIManager reads it) but it's no longer the
  authority — or repurpose it to return `int.MaxValue` still and let GameManager own the cap. Simplest:
  keep HexTile as-is, enforce only in GameManager (HexTile has no research context). UI reads
  `gm.BuilderSlots` for the "(n/cap)" label.
- Test: with no University, a settlement caps at 1 building; build University (needs tier 3) then it's
  already L1 → cap 2; upgrade University to L4 → cap 3.

**Step 6 — Research engine in GameManager.** `GameManager.cs`.
- Fields: `ResearchState _research = new();` `HashSet<BuildingKind> _unlockedBuildings = new();`
  `bool _betterMarket;` Event `public event Action OnResearchChanged;`.
- Methods: `CanResearch` / `StartResearch` / `CompleteResearch` / `EffectiveSecs` / `ScaledGold` /
  `ScaledMana` / `CountBuildings(kind)` / `OwnedSettlementCount` / `RoadGoldFor` /
  `RecomputeBuildTimeMult` (§4.B/4.C). Expose `ResearchState Research => _research;`,
  `int UniversityLevel`, `int BuilderSlots`, `bool IsBuildingUnlocked(kind)`.
- Start `ResearchCoroutine` next to `StartCoroutine(IncomeCoroutine())` (:301).
- **Efficiency on build-time**: add `public float BuildTimeMult => clamp(1 - _research.EfficiencyPct,
  0.4f, 1f);` and multiply it where build/upgrade coroutines READ `BuildSeconds`
  (BuildingConstructionCoroutine start :745/:769, SettlementBuildCoroutine, StructureConstructionCoroutine)
  and where settlement upgrade seconds are set. (Keep catalog values immutable; scale at the call site.)
- **MagicTower / Alliances / Market gate**: make `AvailableFor` results filtered by
  `IsBuildingUnlocked` in `CanBuildBuilding` AND in the UI's build list (UIManager.cs:1043 loop skips
  un-unlocked kinds). Default-unlocked kinds (everything pre-existing) stay available.
- **Roads on travel**: in `ArmySecsPerHex` (:1012) and `EstimateTravelSeconds` (:1006) divide by a
  `RoadSpeedMult` = `1 + 0.10 * _research.RoadTier` (stub: global, not per-tile). Full per-tile road
  drawing deferred (OPEN DECISION (d)).
- Compiles; effects now real but no UI to trigger them yet.

**Step 7 — 3-tab tech-tree UI + entry point.** `UIManager.cs` (new `BuildResearchPanel` /
`PopulateResearch`, parchment-styled).
- **Entry point**: add a **"Research"** button on the University building row in
  `AddBuildingsSection` (UIManager.cs:983 loop — when `b.Kind==University && State==Built`, append a
  `NewBtn("Research")` that calls `OpenResearch()`). Gives a clear, in-context door from the capital
  settlement scroll. (Alt: a top-level HUD button — OPEN DECISION not needed, the settlement button
  reuses the existing UX; add HUD button later if wanted.)
- **Panel shell** (mirror `BuildSettlementPopup` :1607 + `MakeScroll` :1644): a centered `NewPanel`
  with `ParchmentTheme.StylePanel(panel, hero:false)` (paper + ink keyline — NOT the ornate frame),
  an "X" close, a Cinzel title "Research — University L{n}", a 3-button **tab strip** (Military /
  Economy / Development) reusing `NewBtn` accents (active tab = Gilt, others = Neutral), and a
  scrollable content area.
- **Active-research header**: show the `_research.InProgress` slots as a small "Researching: {name}
  {ceil(Remaining)}s" line with a thin progress bar (reuse the build-countdown style); show
  "Slots: used/{ResearchSlots}".
- **Node rows** (per selected tab, `ResearchCatalog.ByTab(tab)`): each node renders a row with name +
  ShortTag + cost (`Gold`/`Mana`), in one of FOUR states:
  - **Researched** → ink-dim "✓ {name}" (Forest tick), no button.
  - **In progress** → "{name} … {ceil(Remaining)}s" + progress bar.
  - **Available** (`CanResearch`) → `NewBtn("Research", Forest)` → `StartResearch(id)`.
  - **Locked** → disabled `NewBtn` labelled by the blocking reason: "Requires University L{req}" /
    "Requires {prereq name}" / "No free slot" / "Need {gold}G {mana}M". (Mirror the existing
    "Requires tier N" disabled-button pattern at UIManager.cs:1007.)
- Subscribe `PopulateResearch` to `gm.OnResearchChanged` and `OnResourcesChanged` (refresh affordability
  live), like the settlement panel subscribes to its events. Remember the selected tab + reuse
  `_settleCollapse`-style state if desired.
- Compiles; full loop playable: open from University → start a node → 5s later effect applies.

**Step 8 — HUD rebuild on army unlock (wire the deferred nit).** `UIManager.cs`.
- The resume doc flags (TODO #2, LOW) that the command strip's army-1..N chips aren't rebuilt when
  `ArmySlots` grows. Now that research raises it: subscribe the command-strip rebuild to
  `OnArmiesChanged` (already fired by `SetArmySlots`) → call a `RebuildArmyHUD()` that re-runs
  `BuildArmyHUD` (UIManager.cs:1673) so new army chips appear. Null-guarded; no crash if skipped.

**Step 9 — Tuning pass / calibration.** Adjust costs, `⟨calibrate⟩` pcts, empire-tax constant after a
playtest. No structural change.

---

## 6. WIRING TABLE (node → existing system touched)

| Node group | Effect | Existing hook touched | File:anchor |
|------------|--------|------------------------|-------------|
| MILITARY (mil_army2..5) | +army token | `SetArmySlots(n)` | GameManager.cs:98 |
| ECONOMY prod-% (eco_food…) | resource +25% | `RealmSim.ProdMult[r]` in `Tick` | RealmSim.cs:184-225 |
| ECONOMY eco_slot | 2nd research slot | `_research.ResearchSlots` | new |
| (University level) | builder slots 1→2→3 | `BuilderSlots` in `CanBuildBuilding` | GameManager.cs:730 |
| DEV dev_eff | −build/research time | `BuildTimeMult` at coroutine start + `EffectiveSecs` | GameManager.cs:745,769 |
| DEV dev_road* | +move, +gold | `RoadSpeedMult` (ArmySecsPerHex/Estimate), `RealmSim.RoadGoldBonus` | GameManager.cs:1006-1013, RealmSim.cs |
| DEV dev_mage | unlock Magic Tower | `_unlockedBuildings` + `AvailableFor` filter | GameManager.cs:730, UIManager.cs:1043 |
| DEV dev_market | better prices + on-map exchange | `_betterMarket` flag (icon deferred) | new |
| DEV dev_alliance | alliances building (stub) | `_unlockedBuildings` (Embassy kind) | new |

**No new persisted state** — `ResearchState`, `_unlockedBuildings`, `_betterMarket` are in-memory; no
save system exists, so array/state additions are migration-free. (State this in the PR note.)

---

## 7. RISKS

- **RealmSim coupling (MED):** RealmSim is deliberately render-free/decoupled. Feeding `ProdMult` /
  `RoadGoldBonus` as plain public fields (set by GameManager) keeps that boundary; do NOT reach back
  into GameManager from RealmSim. Defaults (1.0/0) preserve byte-identical economy until a node fires.
- **R3 builder-slot regression (MED, confirm intent):** capping built plot structures at `BuilderSlots`
  (≤3) reduces R3 dev hexes from 7 usable plots to ≤3. This is the design's stated intent (§2b) but is
  a real nerf to existing R3 — confirm before shipping (tied to OPEN DECISION (a)).
- **University as research host single-point (LOW):** `UniversityLevel` reads the CAPITAL tile only. If
  the capital is ever lost/abandoned, research depth + builder curve collapse to 0 and in-progress
  research should be cancelled. Guard `CompleteResearch`/`CanResearch` against a missing University.
- **Empire-tax balance (LOW, calibrate):** tax raises time/cost while libraries+efficiency cut it; the
  three multipliers can over/under-cancel. The `[1,3]` tax clamp + `[0.4,1]` speed floors bound it;
  tune constants in step 9.
- **Build-time efficiency scope creep (LOW):** `BuildTimeMult` must be applied at EVERY place a build
  countdown is seeded (settlement, building, structure) or efficiency silently no-ops for some builds.
  Enumerated in step 6 — audit all `BuildSeconds` / `UpgradeSeconds` read sites.
- **UI affordability staleness (LOW):** node rows must refresh on `OnResourcesChanged` (Gold/Mana
  change every tick) or "Research" buttons show stale enabled/disabled state — wire both events.
- **Asset/icon gap (LOW):** Magic Tower / University / Library have no bespoke `BuildingArt`; they'll
  render with the generic settlement-building art (no crash). Cosmetic only.

---

## 8. OPEN DECISIONS FOR THE USER (each has a recommended default)

**(a) "Builder slot" semantics.** Does a builder slot = the **total number of structures a hex can
hold** (a hard count cap), or the **concurrent-construction capacity** (how many can build at once,
unlimited total)? Design flagged this ⚠️.
**→ Default: total-structures-held** (hard count cap, 1/2/3). Simpler, directly reverses the no-limit,
and matches "≤3 usable plots." (This is what step 5 implements.)

**(b) MILITARY node count + University-level gating.** Confirm **4 nodes** for army slots 2→5, gated at
University **L1/L2/L3/L4** respectively (+ prior node). Or fewer/cheaper, or different uni levels?
**→ Default: 4 linear nodes, uni L1/L2/L3/L4 + prior-node prereq** (table in §3).

**(c) Empire-size-tax formula.** What scales research cost/time with empire size?
**→ Default: `× (1 + 0.10 × (ownedSettlements − 1))`, clamped `[1, 3]`, applied to Gold, Mana AND
time.** Tunable in step 9.

**(d) DEVELOPMENT — build fully now, or stub for a later pass?** Roads (per-tile drawing + 5 tiers),
Alliances, and the Market on-map exchange icon are each a sizable feature.
**→ Default: ship Efficiency + 2nd-research-slot + Mage→Magic-Tower FULLY; STUB roads (global
move/gold multiplier, tiers 1-2 only), Alliances (Embassy unlock flag), and Market (better-prices flag,
no on-map icon) for a later pass.** Keeps this plan ≤18 nodes and bounded.

**(e) Unit Upgrades screen — in scope here?** The resume doc lists it as **TODO #5 (separate)**.
**→ Default: OUT of scope for this plan.** Build it as its own off-tree, Gold-funded screen later.
