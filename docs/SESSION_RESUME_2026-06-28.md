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

## DONE this session (all on branch, audited, compile 0)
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
1. **Army + battle rework** — build per docs/P_CORE_R5_BUILD_PLAN_army_battle.md (steps E1-E9), then
   battle-equivalence + economy auditors. (HIGH-risk items: plunder killed-delta fix, per-type
   write-back, only 3 sprite folders exist for 5 armies.)
2. **Recruit & army-HUD UI:** recruit menu show % of pop; allow manual entry of % OR total men
   (text field); add DISBAND control. Army action HUD: hide Move/Camp/Occupy when no army; move the
   action HUD to the LEFT + restyle (parchment).
3. **Parchment UX pass:** research good-looking medieval/parchment UI (aged-paper bg, ink text, framed
   borders, readable serif; procedural vs SpriteCook texture); apply across panels/boxes/tabs/buttons
   in UIManager/HexManageController/TerritoryInspector.
4. **R5 research layer:** University + Library buildings; research engine (5s, 1→2 slots, Efficiency,
   empire tax); 3-tab tech-tree UI (parchment-styled); wire Military→SetArmySlots, Economy→production%
   + builder-slot recap, Development→projects (roads/alliances/mage-tower/market exchange).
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

## Pointers
- Source of truth design: docs/P_CORE_R5_DESIGN.md (+ §-history). Army/battle plan:
  docs/P_CORE_R5_BUILD_PLAN_army_battle.md. Audit: docs/AUDIT_2026-06-28.md. Build plan: doc §6.
- Compile: tools/compilecheck.sh. Unity 6000.0.72f1. ~14k LOC across Assets/Scripts.
