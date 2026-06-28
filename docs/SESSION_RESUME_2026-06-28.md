# SESSION RESUME — HexConquest, 2026-06-28

Read this FIRST when resuming (e.g. after a Claude Code restart to load the Unity MCP). It captures
the full state, what's done, what's left, the design decisions, how to verify, and how to use MCP.
Everything is on branch **`refactor/realm-sim`** and **UNCOMMITTED** (user hasn't asked to commit).

## How to verify anything
- Fast compile (ground-truthish): `bash tools/compilecheck.sh` → must end `0 total error(s)`.
- Unity ground truth: editor is open; check `~/Library/Logs/Unity/Editor.log` for `error CS`.
- In-game (after restart loads MCP): use the `mcp__UnityMCP__*` tools to enter play, recruit,
  trigger a battle, and READ THE CONSOLE yourself. **Do NOT ask the user to read the Unity console
  — they are not Unity-literate this session.** GUI/inspection toolchain (cliclick/screencapture/
  osascript/Unity binary/logs) is already permission-allowlisted in ~/.claude/settings.json.

## MCP (wired up 2026-06-28)
- `UnityMCP` registered (project-local) via `claude mcp add --scope local --transport stdio UnityMCP
  -- <uvx> --from 'mcpforunityserver>=9,<10' mcp-for-unity`. `claude mcp list` shows ✔ Connected.
- Package: CoplayDev `com.coplaydev.unity-mcp` v9.6.6 (bridge live in the running editor).
- **Tools load at session start** → after a restart the `mcp__UnityMCP__*` tools are callable; this
  is the reason for the restart. Use them to drive/inspect the editor instead of cliclick.

## Working style (user preference)
Build with agent teams: researcher → builder(s) → adversarial auditor(s); use deep-research when
useful; verify with compilecheck after every change; KEEP COMPILE GREEN per step. Don't commit
unless asked. For UX/UI work, research a better/more-intuitive/better-looking approach first.

## DONE — SESSION 2026-06-28b (continuation; UNCOMMITTED; compile 0; agent-team built+audited)
- **A. Army+battle rework** (TODO #1) — armies 1→≤5 (SetArmySlots research hook), spawn-in-region,
  ≤10 dynamic battle sprites + per-type write-back + D5 plunder killed-delta fix. 2 auditors PASS;
  1 fix (FindFreeTileInRegion no longer stacks armies). See TODO #1 below.
- **B. Recruit + command-strip UI** (TODO #2) — single-field+shared-headroom recruit (kills
  over-alloc), RECRUIT/DISBAND toggle + DisbandMen API, left HORIZONTAL command strip. Auditor PASS;
  orchestrator fix = first-recruit-at-0-men reachable. See TODO #2.
- **C. Parchment theme** (TODO #3) — HYBRID, ParchmentTheme.cs + 5 SpriteCook assets + Cinzel/EBGaramond.
  Code-audit found 4 HIGH invisible-text bugs + 1 washed-out-stats bug → ALL FIXED & LIVE-VERIFIED in a
  GUI playthrough. ArmyMenu ornate frame deferred (too thick) → keyline. See TODO #3.
- Prior R5-core "everything UNCOMMITTED" note was STALE: R5 core IS committed (`3f2ed73`). This
  session's A/B/C are the only uncommitted work (user hasn't asked to commit). 9 files changed +
  ParchmentTheme.cs + Resources/{Parchment,Fonts} + docs/PARCHMENT_ASSETS.md.

## DONE — SESSION 2026-06-28a (the earlier long session, NOW COMMITTED `3f2ed73`/`5a50af2`)
1. **Defence-inversion bug fixed** (DRIFT-2/ARCH-7) — bonuses over DefenderAllHexes → DefenderDefenceMult.
2. **RealmSim extraction** — economy/tick lifted out of GameManager into render-free RealmSim.cs +
   RealmInterfaces.cs (byte-identical, audited).
3. **Deep audit** → docs/AUDIT_2026-06-28.md (25 findings).
4. **Locked-items batch:** instant capital, free Walls L1, build 3s/upgrade 5s, NO building-slot
   limit (⚠️ R5 REVERSES this → research-gated 1→3), Royal-Barracks-only on capital, Mine retired as
   a settlement (kept as StructureKind), upgrade-no-longer-zeroes-pop, hover+click region highlight.
5. **HUD batch:** UINum.Fmt (commas <10k, k/m/b ≥10k), resource panel, scroll, collapsible sections.
6. **R5 CORE (combat/army):** UnitData IS a regiment (int Men; Defence + MapMoveSpeed stats;
   PerManHP=round(HpPerMan×hpMult) so Men=1 == pre-R5). 8% MobilizableMen hard cap. ≤5 regiment
   slots via `_regimentSlots`/`SetRegimentSlots`. Heroes-III attrition. Mages keep Mana+MagePop+40%
   gate. Garrison→sized regiments. Movement-speed travel. Upkeep×men. Audited PASS; fixes applied
   (battle reads Data.Attack so upgrades work; payout retuned).
7. **Playtest-1 fixes:** zoom blocked over UI; empty armies invisible until trained; `RecruitMen`
   API; costs recalibrated + starting resources raised (F/W 1200, Stone 600, Gold 800, Mana 400,
   Metal 300); **Metal** resource added (Mine→Metal, new Quarry→Stone); resource HUD → top-right + 6
   resources + Pop/Army column; recruit SLIDER + capacity bar; army HUD hidden until army-with-men;
   battle per-unit HP bars + men label; **region highlight** = translucent fill + accent rim + pulse.
   All audited CLEAN.
8. **Playtest-2 (partial):** resource-number CLICK-TOGGLE (full ↔ abbreviated) — DONE.

## RESOLVED DESIGN MODELS (authoritative — see P_CORE_R5_DESIGN.md)
- **Armies = map tokens**, start 1, **research unlocks up to 5 armies** (`SetArmySlots` hook).
  Buildings (incl. Royal Barracks) grant NO army slots. Army appears in the REGION it was trained in,
  on a FREE tile (no stacking on units).
- **Battle = ≤10 dynamic-capacity sprites/side**: base ~50 men/sprite; if >10 would be needed,
  allocate 10 slots across types proportional to men (largest-remainder), capacity scales up. Per-type
  post-battle casualty write-back. Full plan: **docs/P_CORE_R5_BUILD_PLAN_army_battle.md**.
- **Research/University tech tree** (designed, not built): 3 shallow tabs (≤~18 nodes), University
  (capital tier 3, upgradeable; Libraries speed; 5s research; 1→2 research slots; Efficiency node cuts
  research+build times; empire-size tax). MILITARY tab = **+ARMY slots 1→5** (reconciled: research
  gates ARMIES now, not regiment slots). ECONOMY tab = per-resource production % nodes + **builder
  slots 1→2(uniL1)→3(uniL4)** (REVERSES the current no-limit). DEVELOPMENT tab = roads (5 tiers,
  uni-gated, +move/+gold), alliances building (placeholder), mage→Magic Tower, market + on-map
  exchange icon. **Unit Upgrades** = SEPARATE off-tree screen (per-unit dmg/HP/def/speed %, Gold-funded).
- Mobilization 8% hard cap; mages = separate Mana+MagePop gate.

## TODO (ordered) — the rest of the program
1. ~~**Army + battle rework**~~ ✅ **DONE + audited + 1 fix (2026-06-28b), compile 0, NOT committed.**
   Built steps E1-E8 per the build plan (E9 research hook left unwired, by design). 2 adversarial
   auditors: **battle-equivalence = PASS**; **economy/plunder = PASS on all HIGH items** (D5 killed-delta
   verified conquest-pays->0 regression GONE; per-type write-back men-conserving; SetArmySlots sole
   army-count hook with ZERO building paths; NullRef hunt clean). 1 fix applied: FindFreeTileInRegion
   now returns only a free tile or null (was returning an occupied tile when a region is saturated →
   would stack 2 army tokens once research unlocks armies). KNOWN-DEFERRED nits below.
2. ✅ **Recruit & army-HUD UI — DONE + audited PASS (2026-06-28b), compile 0, NOT committed.** Built
   per the locked decisions below. Auditor verified: over-allocation invariant holds (batchCap =
   MobilizableMen − TotalMenOwned; RecruitMen re-clamps at commit so no overspend), `DisbandMen` refund
   parity EXACT vs DisbandFromArmy, first-recruit-at-0-men REACHABLE (orchestrator fix: strip shows when
   hasMen||canRecruit; movement verbs+Disband gated on hasMen, Recruit gated on RaisePoints>0), terrPopup
   Move/Occupy buttons intact. 3 LOW notes ALL research-gated (deferred to TODO #4): when SetArmySlots
   raises ArmySlots>1, the strip/selector chips + "Into army" toggles need a REBUILD path; visibility
   uses active-army-only hasMen (multi-army empty-active could strand switching); saturated-region
   muster leaves army men-but-unplaced (Move no-ops). Original locked decisions:
   - Recruit control = **lighter single-field**: one slider per type + ONE editable men InputField per
     row + a "(N% of pool)" readout. Fix the over-allocation nit via SHARED HEADROOM: each row's
     slider.maxValue = thisRowMen + remaining(MobilizableMen budget), recomputed every change.
   - Disband = **RECRUIT/DISBAND mode toggle** at top of the menu, reusing the same rows (fields
     subtract in Disband mode). Add a thin `DisbandMen(armyIdx,type,men)` API mirroring RecruitMen
     (current disband is chunk-based).
   - Action bar = **left-anchored HORIZONTAL command strip** (user note: horizontal, not vertical):
     Move/Camp/Occupy + Recruit/Disband + the Army 1–5 selector chips together, hidden unless
     `ActiveArmy != null && ActiveArmy.TotalMen>0`. Move off bottom-center, keep clear of top-right HUD.
3. ✅ **Parchment UX pass — DONE + audited + LIVE-VERIFIED in-game (2026-06-28b), compile 0, NOT
   committed.** HYBRID built: new `Assets/Scripts/ParchmentTheme.cs` (palette Color consts, lazy/cached
   9-slice sprite loaders w/ graceful null fallback, Cinzel/EBGaramond fonts, TextInk/OnPaper/AccentText
   mappers, StylePanel). Centralized defaults in NewTxt/NewBtn/NewPanel/AddPanelOutline (+ HexManageCtrl
   MkPanel/MkLabel/MkButton/AddOutline) — dark-ink-on-paper. Assets: `Assets/Resources/Parchment/*.png`
   (grain/frame/banner/wax_seal/corner_ornament — SpriteCook, IDs in docs/PARCHMENT_ASSETS.md) +
   `Assets/Resources/Fonts/{Cinzel,EBGaramond}.ttf`. Theming code-audit found **4 HIGH invisible-text
   bugs (dark ink on un-converted dark-navy bg)** — ALL FIXED + verified: recruit number field,
   name-entry field, recruit row header, build progress-bar countdown. **Settlement stat lines were
   washed-out** (AddStatLine set a raw light color) → FIXED via TextInk, verified readable in-game.
   **ArmyMenu ornate hero frame NOT enabled** (0.14 border renders ~143px, swallows the 620px panel) —
   switched to paper+ink keyline (matches every verified panel); added `pixelsPerUnitMultiplier=5` to the
   frame code so a future ~28px ornate band is possible once a ≥30px content margin is added + verified.
   LIVE-VERIFIED via GUI playthrough (start screen, name entry "ALDORIA" readable, found-capital YES/NO,
   capital panel all stats readable in ink w/ Cinzel title + forest Upgrade btn + gold collapsibles,
   resource HUD, hover/garrison popups, 3D map renders fine). **NOT live-driven: the recruit menu +
   command strip** (need a Barracks built; fiddly to reach via cliclick) — but they reuse the identical
   verified keyline styling + the audit-fixed row text, so high-confidence. TerritoryInspector/Battle
   banners deliberately kept dark scrim (sit over live 3D). Procedural icon glyphs kept as-is.
4. ✅ **R5 research layer — DONE + audited (both stages), compile 0, NOT committed.** Built per
   docs/P_CORE_R5_BUILD_PLAN_research.md + the 4 LOCKED user decisions (★ block in that doc). New
   `ResearchCatalog.cs` (node table) + `ResearchState.cs`; engine in GameManager (ResearchCoroutine,
   CompleteResearch dispatch, gentle empire-tax ×[1,2], Library speed-up, Efficiency cut), University
   (capital tier≥3, L1–L5) + Library + MagicTower + Embassy buildings, RealmSim.ProdMult[6]/RoadGoldBonus,
   3-tab parchment tech-tree UI + Research button on University + on-map exchange panel + roads HUD chip.
   **Decisions:** (a) builder slot = CONCURRENT-build limiter 1→2→3 (BuildingSlotCap stays int.MaxValue,
   R3 keeps 7 plots); (b) Military = 4 nodes army-slots 2-5 @ UniL1-L4; (c) empire-tax gentle +5%/cap 2×;
   (d) Development FULL (5-tier roads w/ move+gold, MagicTower, Embassy, Market exchange). Stage-1 audit:
   no HIGH, fixed MED (Efficiency now cuts settlement build time) + 2 LOW (cancel frees build slot, icon
   leak). Stage-2 audit: exchange/roads/gating all PASS, fixed 1 MED (University UPGRADE no longer wipes
   in-flight research — guard now keys off UniversityExists not level). KNOWN: roads = global HUD chip
   not per-tile meshes (perf/risk; note for later); base Market building intentionally ungated (dev_market
   unlocks the EXCHANGE, not the building); army-slot UI rebuild on SetArmySlots wired (closes a TODO-#2
   research-gated LOW). NOT live-driven in-game (needs a University built; deep to reach via cliclick) —
   engine heavily audited + UI reuses the live-verified parchment path.
5. **Unit Upgrades screen** (off-tree, per-unit % tracks, Gold-funded).
6. **Dead-code & artifact cleanup** (user asked): remove genuinely-dead/vestigial code & files —
   candidates: `SettleKind.Mine`+TMine table (Mine is now a StructureKind), `AssignBiomeResources`
   dead body (HexGrid), ResourceType/SetResource/BuildResourceIcon (R0), CharacterMover.
   ShowCarriedResource, the stock `Assets/InputSystem_Actions.inputactions` (unused FPS template),
   legacy `BuildingDef` (only .Category used), BuildingArt legacy district art (BuildFort/BuildTower),
   dead `TotalUnitsOwned`/`RecomputeRegimentsFromHP` (after the battle rework), root `mono_crash.*.json`.
   Be judicious — keep future-planned stubs (alliances building). Verify compile after deletions.

## Known cosmetic nits (not blocking)
- First regiment's "Mustering…" countdown is hidden (army invisible during its first muster).
- Recruit sliders can VISUALLY over-allocate across types; commit re-clamps so no overspend.
- Metal is produced but not yet spent in any cost (intentional for now).
- **(army/battle rework, LOW, deferred — both auditors):** battle ≤10 sprites placed against per-arena
  formation keys; if a side ever fields >keys.Count sprites (only a degenerate ~1-hex region; keys are
  ~13 ≥ 10 max today so unreachable) the surplus sprites stay full-HP and reconcile counts them as
  survivors → under-counted plunder + phantom garrison men. Fix later by capping sprites to keys.Count
  or summing only deployed sprites. Geometrically defended for now.
- **(army HUD, LOW, future):** UIManager army-button row isn't rebuilt when ArmySlots grows; a
  research-unlocked army gets no HUD button until a HUD rebuild (null-guarded, no crash). Wire when the
  research layer lands. xOffsets/labels arrays already extended to 5 (layout for armies 3-5 is placeholder).
- **(design note):** mid-battle RETREAT is casualty-free (OnBattleRetreat doesn't reconcile → army keeps
  full pre-battle Men). Confirm this is intended when the recruit/HUD pass touches retreat.

## Pointers
- Source of truth design: docs/P_CORE_R5_DESIGN.md (+ §-history). Army/battle plan:
  docs/P_CORE_R5_BUILD_PLAN_army_battle.md. Audit: docs/AUDIT_2026-06-28.md. Build plan: doc §6.
- Compile: tools/compilecheck.sh. Unity 6000.0.72f1. ~14k LOC across Assets/Scripts.
