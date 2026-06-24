# Hex Building Management — Design (Phase 1)

> Status: DESIGN (pre-implementation, AUDITED). Authored by two design agents (UX lane + systems
> lane), consolidated, then audited by two more agents. Audit resolutions are in §3.
> Phase 2 (city-center / capital unique systems, City/Castle/Town) is explicitly OUT OF SCOPE here.

## 3. Audit resolutions (applied before implementation)

- **[BLOCKER, A1#13] Per-hex selection:** `OnGroupClicked` returns early when the group is already
  selected, so clicking a *different* hex in an owned territory won't re-fire. Add a dedicated
  `GameManager.OnOwnedHexClicked(HexTile)` event fired from `OnTileClicked` (after capturing
  `LastClickedTile`), independent of the group-selection dedup. UI listens to this for the Manage icon.
- **[MAJOR, A1#15] Update teardown race:** `GameManager.Update` (catch-all `ClearSelection` at ~:150)
  would destroy the management UI when a `BuildSlotMarker` is clicked. Add `bool IsManaging` guard at
  the top of `Update` (early-return while focused/placing).
- **[MAJOR, A1#8] Archer attack bonus:** apply `_atkMult` at BOTH `BattleUnit.DoAttack` (melee, :259)
  AND `FireArrow` (arrow hit, :296).
- **[MAJOR, A2#2/#3] Combat bonus rule:** bonuses come from the **attacking territory's own hexes**
  (`AttackerAllHexes`). `mult = 1 + Σ(bonus fractions)`. CLAMP: `AttackerAttackMult ≤ 2.0`,
  `AttackerDefenceMult ≤ 2.5` to prevent runaway stacking. Computed in `LaunchBattle` after
  `AttackerAllHexes` is assigned, before `bm.Begin`.
- **[MAJOR, A2#5] Resource/beast interaction:** buildings may occupy any free slot regardless of the
  hex's `Resource`; slot income ADDS to tile income (independent). Beast hexes are neutral (not owned),
  so no conflict.
- **[MAJOR, A2#6] Ownership loss:** if a hex stops being owned, its slots are cleared (buildings lost).
  Not reachable in current PvE, documented as the rule.
- **[MAJOR, A2#7] Inspector reachability:** owned-hex click no longer auto-launches TerritoryInspector;
  instead the Manage popup carries an explicit "Inspect Region" button that calls `LaunchInspector`.
- **[A2#9] Test economy:** seed a starting stockpile (Food/Wood/Stone = 60 each, Mana 0) in
  `GameManager.Start` so the ~10s loop is testable without a long grind.
- **[A2#11] Completed-building info:** clicking a Built slot opens the left info popup in READ-ONLY mode
  (description only, no Cancel). Under-construction slots show description + progress + Cancel.
- **[A2#13 simplify] Class count:** merge `HexZoomController` into `CameraController` (`FocusHex` /
  `RestoreView` methods + `InputLocked`); fold `ScrollPanelUI` unroll/teardown into `UIManager` methods.
  Remaining new classes: `BuildingDef`/`BuildingDefs` (+`BuildingArt` static), `BuildSlotMarker`,
  `HexManageController`. (`UITween` → small private coroutine helpers in `UIManager`.)
- **Minors:** `CameraController.Zoom` is private → set `orthographicSize` directly then clamp; reset all
  battle mults to `1f` (not 0f) in `BattleContext.Reset`; update BOTH `UpdateResourceDisplay` callers
  (UIManager ~:93 init and ~:171) for the 4-arg `OnResourcesChanged`.
- **Notes:** `FootprintSlots` stays as a forward-looking field (always 1 in Phase 1). Mana has no sink
  yet (research stub) — accumulates inertly by design.

---


## 0. Resolved decisions (from the user)

- **Art:** procedural meshes + code-drawn textures, matching the existing game style. Panel icons
  built procedurally now, but kept **swappable** so AI-generated (SpriteCook) icons can drop in later.
- **Hex subdivision:** 6 equal **triangular wedges**, drawn as a transparent dashed overlay.
  The wedges are **purely decorative / non-interactive**. Build *slots* (the click targets) are
  separate small footprint markers at each wedge centroid (6 slots per hex).
- **Modifier depth:** "Build foundations now." Mana is a real resource; Mine/Farm/Lumberyard/Mage
  Tower feed passive income; Fort + Mage Tower apply a **real** battle bonus via `BattleContext`.
  Tower "view enemy armies" and Mage Tower "research speed" are **explicit no-op stubs** (no enemy
  AI / research system exists; enemies will be other players later).
- **Castle/city-center:** separate. The capital (existing castle + wall flow) is **untouched** this
  round. City/Castle/Town and unique city systems are Phase 2. Phase 1 is **regular owned hexes only**.

### Phase 1 building roster (regular owned hexes)
Economy: **Mine** (Stone), **Farm** (Food), **Lumberyard** (Wood).
Military: **Fort** (atk+def battle bonus), **Tower** (def bonus; vision = stub).
Special: **Mage Tower** (global limit 3; +Mana, atk/def, research stub), **Village** (global limit 3).

---

## 1. UX / Visual design

### 1.0 Inherited conventions
- All UI built at runtime in `UIManager.cs` via `NewPanel/NewBtn/NewTxt/NewImg/Rt/GetFont`. No prefabs.
- Point-anchor system, reference res 1920×1080, `CanvasScaler` matchWidthOrHeight 0.5.
- Management feature gets a **parchment** visual identity (warm tans) distinct from the cold
  navy/military popups. Mesh idiom: `CreatePrimitive` → destroy collider → `MakeMat(color)` (Unlit/Color).
- World facts: pointy-top hex radius `R = 2.5`; vertex i at angle `(90 - i*60)°`; iso cam Euler(30,45,0),
  orthographic; `CameraController.Zoom` clamps orthoSize [8,95]; no focus-to-hex helper exists (added).

### 1.1 Routing resolution (CRITICAL — must agree before coding)
Today clicking an **owned** regular hex goes `OnTileClicked → OnGroupClicked → OnTileSelected(group rep)
→ UIManager → LaunchInspector(group)` (full-screen 3D TerritoryInspector). Two problems:
1. There is no lightweight popup path for an owned hex.
2. The event delivers the **group representative** tile, not the literally-clicked hex.

**Resolution:**
- Add `GameManager.LastClickedTile` (the actual `HexTile` from `OnTileClicked`) so per-hex management
  targets the right hex.
- In `UIManager.OnTileSelected`, for an owned regular hex: **show the floating Manage icon** instead of
  auto-launching the inspector. Keep the 3D inspector behind an explicit "Inspect Region" affordance.

### 1.2 Floating "Manage" icon
- 56×56 circular wood/parchment button with gold rim; hammer+gear glyph. Anchored bottom-left pivot,
  positioned by world→screen projection of `tile.position + up*1.6`, divided by `_canvas.scaleFactor`,
  offset (+40,+34), clamped 30px from edges. Tracked in `LateUpdate` while visible. Scale-pop on appear.
- Rule: owned regular hex → show Manage icon, hide territory popup. Unowned/neutral → territory popup as
  today. Icon hides on `OnSelectionCleared`, on opening the panel, and when the tile is off-screen.

### 1.3 Focus-to-hex camera + dashed wedge overlay
- New `HexZoomController` on Main Camera (sibling of `CameraController`; add `CameraController.InputLocked`).
  - `FocusHex(tile, targetOrtho=11, dur=0.45, onArrived)`: save pos/size, lock input, tween position to
    `tile.position - cam.forward*60` and orthoSize to ~11 (smoothstep). `RestorePrevious(dur)` reverses.
- `HexWedgeOverlay` GO parented to the focused tile: **6 dashed LineRenderers**, one spoke from center to
  each corner, Y=+0.2, width 0.07, parchment-white 50% alpha, sortingOrder 6. **Dashing** via a cached
  1×8 alternating-alpha texture, `textureMode = Tile`, `mainTextureScale.x = spokeLen / 0.25`. Non-interactive
  (no colliders, ignored layer). Destroyed on close.

### 1.4 "Management" scroll panel (right side)
- `BuildManagementPanel()` + `ScrollPanelUI` driver. Root panel (1,0.5) pos (-18,0) size 360×640,
  parchment fill, dark leather outline, top+bottom **rolled-edge** bars, title "Management" (dark ink),
  X close top-left, divider, masked `ScrollViewport` content host.
- **Unroll animation** (`ScrollPanelUI.Open/Close`): body `sizeDelta.y` tween 40→640 (0.35s ease-out),
  content `CanvasGroup.alpha` 0→1 starting at t=0.18. Close reverses then deactivates and fires a callback
  (teardown overlay/markers + restore camera). Uses new `UITween` coroutine helper (no external lib).

### 1.5 Collapsible categories + build rows
- Use `ScrollRect` + `VerticalLayoutGroup` + `ContentSizeFitter` for overflow/reflow.
- Category headers (Economy / Military / Special): 336×40 band, caret ▸/▾ toggle, name, optional "n/3" badge.
  Click toggles content `SetActive` (+ optional height tween).
- Build row (336×64 card): left = icon 44×44 + name + sub-line; middle = colored cost chips (resource-colored
  `NewImg` swatch + number; **no unicode emoji** — built-in font can't render them) + build-time "8s"; right =
  green Build button (76×44). Disabled idiom: `interactable=false`, desaturate card, red cost chips when
  unaffordable; swap label to "Max"/"No slots" when limited/full. Row refresh subscribes to `OnResourcesChanged`.

### 1.6 Build slot markers (6 wedge centroids)
- `BuildSlotMarker` MonoBehaviour, one per wedge, parented to `HexBuildSlots`. Position =
  `(center + WorldPoly[i] + WorldPoly[i+1]) / 3 + up*0.08`. Has `SlotIndex`, `Tile`, `SetState`, `OnMouseDown`.
- States: **Empty** (faint plot disc, hidden unless placing — recommended), **PlacementHighlight** (pulsing
  green disc + bobbing chevron), **Occupied** (replaced by building mesh + shadow disc), **UnderConstruction**
  (building mesh at reduced height/alpha + scaffold + yellow flag + countdown billboard). Destroyed on close;
  built building meshes belong to the tile/data layer.

### 1.7 Build flow (placement mode)
`HexManageController` orchestrator with `Mode {Browsing, Placing}`:
1. Click row Build → `EnterPlacement(type)`: collapse panel to a "Placing… (Esc to cancel)" tab, show all
   empty slots as PlacementHighlight, show hint banner + Cancel button. (If no empty slots, flash row red,
   don't enter.) Optional ghost-mesh preview under cursor.
2. Click an empty slot → `ConfirmPlacement(slot)`: call `GameManager.StartBuild`; slot→UnderConstruction;
   restore panel; scale-pop feedback.
3. Cancel (Esc / Cancel button / click empty terrain / panel tab) → `ExitPlacement()`. No spend until confirm.
- Slot colliders must win over hex collider; hex re-selection suppressed while `IsFocused || Placing`.

### 1.8 Under-construction info popup (left side)
- `BuildConstructionInfoPopup()` + `ShowConstructionInfo(slot)`. Left-side parchment panel (0,0.5) pos (18,0)
  300×300: X close, title=building name, icon, description, **progress bar** (bg + green fill scaled by
  elapsed/total) with centered countdown text, **Cancel Build** button → `GameManager.CancelBuild`. Updates
  from `OnBuildStateChanged` while targeting that slot.

### 1.9 In-world meshes + swappable icons
- New `static class BuildingArt`: `BuildMesh(BuildingType, parent)` and `MakeIconTex(BuildingType)`.
  Each building = small primitive parts-list (footprint <1.0 WU, height 0.4–0.9 WU) + flat shadow disc.
  Designs: Mine (earth base + cart + ore), Farm (tilled field + gold crop rows + red barn), Lumberyard
  (platform + horizontal log stack + lean-to), Fort (stone keep + merlons + banner), Tower (slim shaft +
  crown + conical roof + pennant), Mage Tower (violet shaft + faceted top + floating crystal), Village
  (3 little houses + well/tree).
- Icons: `GetIcon(BuildingType)` checks a `Dictionary<BuildingType,Sprite>` override registry first
  (`RegisterIcon` for future SpriteCook PNGs), else falls back to `MakeIconTex` (colored 32×32 baked
  emblem). Panel rows + popups always call `GetIcon` so swapping art needs no row code changes.

### 1.10 New UX classes/methods
- Classes: `HexZoomController`, `BuildSlotMarker`, `HexManageController`, `ScrollPanelUI`, `UITween` (static),
  `BuildingArt` (static).
- `UIManager`: fields `_manageIcon/_manageTile/_mgmtPanel/_scrollUI/_manage/_constructionPopup` (+ widget refs);
  builders `BuildManageIcon/BuildManagementPanel/BuildConstructionInfoPopup`; logic `ShowManageIcon/HideManageIcon/
  UpdateManageIconScreenPos/OpenManagement/CloseManagement/ShowConstructionInfo/HideConstructionInfo/
  RefreshBuildRows/PopulateBuildRows`.
- Wiring: `OnTileSelected` branch (§1.1); `OnSelectionCleared`→hide/close; Manage onClick→FocusHex→Begin+Open;
  panel X→Close→teardown+Restore; `OnResourcesChanged`→RefreshBuildRows; subscribe `OnBuildStateChanged`.

---

## 2. Systems / data design

### 2.1 `BuildingDef.cs` (new) — enum + table (no ScriptableObjects)
`BuildingType {None, Mine, Farm, Lumberyard, Fort, Tower, MageTower, Village}`,
`BuildingCategory {Economy, Military, Magic, Civic}`, `struct BuildCost {Food,Wood,Stone,Mana}`,
`class BuildingDef {Type, DisplayName, Description, Category, Cost, BuildSeconds, FootprintSlots,
GlobalLimit, FoodPerTick, WoodPerTick, StonePerTick, ManaPerTick, AttackBonus, DefenceBonus}`.
Static `BuildingDefs.Get(type)` / `.All` (mirrors `TerritoryGroup.Palette` static-table pattern).

| Building | Cat | Food | Wood | Stone | Mana | Build s | Slots | Limit | Per-tick | Combat |
|---|---|---|---|---|---|---|---|---|---|---|
| Farm | Economy | 0 | 20 | 0 | 0 | 10 | 1 | ∞ | +2 Food | — |
| Lumberyard | Economy | 0 | 0 | 15 | 0 | 10 | 1 | ∞ | +2 Wood | — |
| Mine | Economy | 0 | 30 | 0 | 0 | 10 | 1 | ∞ | +2 Stone | — |
| Tower | Military | 0 | 20 | 40 | 0 | 10 | 1 | ∞ | — | Def +10% (vision STUB) |
| Fort | Military | 0 | 40 | 60 | 0 | 12 | 1 | ∞ | — | Atk +15%, Def +25% |
| Mage Tower | Magic | 30 | 30 | 30 | 0 | 12 | 1 | **3** | +1 Mana | Atk +10%, Def +10% (research STUB) |
| Village | Civic | 40 | 60 | 20 | 0 | 12 | 1 | **3** | +1 Food, +1 Wood | — |

### 2.2 Per-hex slots (`HexTile.cs`)
- `SlotWorldPos(slot, y=0.05)`: bisector angle `(60 - slot*60)°`, radius `R/√3 ≈ 1.443` (derive from `R=2.5`
  or from `WorldPoly` to stay orientation-safe).
- `enum SlotState {Empty, UnderConstruction, Built}`; `class BuildSlot {BuildingType Building; SlotState State;
  float BuildTimeRemaining; GameObject Visual;}` (`[Serializable]`, JSON-ready for future saves).
- `const int SLOT_COUNT = 6`; `BuildSlot[] Slots` inited in `InitHex`. Mutators: `SlotIsFree/GetSlot/
  FirstFreeSlot/SetSlotConstruction/SetSlotBuilt/ClearSlot` (HexTile owns its data; `SetSlotBuilt` is the
  building-mesh visual hook for the UX lane). In-memory only (matches rest of game).

### 2.3 Build state machine (`GameManager.cs`, generalizes the wall)
- Event `OnBuildStateChanged(HexTile hex, int slot, BuildingType type, SlotState state, int countdownSecs)`.
- `CanBuild(type,hex,slot)`: gameplay+ownership+slot-free+global-limit+affordability.
- `StartBuild`: deduct cost, fire `OnResourcesChanged`, `hex.SetSlotConstruction`, fire `OnBuildStateChanged`,
  start `BuildCoroutine` (per-slot, mirrors `WallCoroutine`; ticks countdown each frame; on done
  `SetSlotBuilt` + Built event). Coroutine re-checks `State==UnderConstruction` each iteration to abort cleanly.
- `CancelBuild`: only while UnderConstruction; **50% refund** (round down); `ClearSlot`; events. Completed
  buildings cannot be demolished in Phase 1.

### 2.4 Global limits
- `CountBuildings(type)` iterates `_grid.AllGroups()` owned members, counting slots that are **Built OR
  UnderConstruction** (prevents queueing past the cap). `CanBuild` calls it when `GlobalLimit > 0`. UX shows "n/3".

### 2.5 Mana resource
- `GameManager.Mana` (start 0 — only flows once a Mage Tower is built).
- **`OnResourcesChanged` becomes `Action<int,int,int,int>` (food,wood,stone,mana).** Call-sites to update:
  decl (GM:62), HarvestCoroutine (GM:320), PassiveIncome (GM:565), BuildWall (GM:581), new StartBuild/CancelBuild,
  and `UIManager` handler (UI:169) + resource display (UX adds Mana label). Do as one atomic commit.

### 2.6 Economy modifiers (`PassiveIncomeCoroutine`)
- After existing resource-tile counting, add a pass over each member's Built slots summing
  `Food/Wood/Stone/ManaPerTick` from `BuildingDefs.Get`. Additive stacking with tile income. Add `Mana += mana`,
  include mana in the "any income" guard, emit 4-arg event.

### 2.7 Combat integration (Fort + Mage Tower → battle)
- `BattleContext` new statics: `AttackerAttackMult, AttackerDefenceMult, DefenderAttackMult, DefenderDefenceMult`
  (all reset to 1f), `AttackerHasVision=false` (stub). 
- `GameManager.LaunchBattle`: `ComputeMilitaryBonuses(AttackerAllHexes, out atkMult, out defMult)` sums
  `AttackBonus/DefenceBonus` over Built slots of the **attacking territory's** hexes; assign to context.
  Defender mults stay 1 (PvE garrison has no buildings). 
- `BattleUnit`: capture `_atkMult/_defMult` in `Init` from context by side. Outgoing damage `* _atkMult` in
  `DoAttack` (melee + arrow); incoming damage `/ _defMult` in `TakeDamage`. **Never mutate shared `UnitData`**
  (transient locals only). 
- Stubs: Tower vision sets `AttackerHasVision=true` but nothing consumes it; research has no field. Both marked
  `// STUB`.

### 2.8 File-by-file changes
- **New:** `BuildingDef.cs` (+ `BuildingArt.cs`, `HexZoomController.cs`, `BuildSlotMarker.cs`,
  `HexManageController.cs`, `ScrollPanelUI.cs`, `UITween.cs` from UX lane).
- **HexTile.cs:** slot data + methods (init at ~:164, methods near `ShowWall` ~:330); `SetSlotBuilt` visual hook.
- **GameManager.cs:** `Mana`; 4-arg `OnResourcesChanged`; `OnBuildStateChanged`; `LastClickedTile`;
  `CanBuild/StartBuild/CancelBuild/BuildCoroutine/CountBuildings/ComputeMilitaryBonuses`; PassiveIncome slot pass;
  update 3 Invoke sites; set battle mults in `LaunchBattle`.
- **BattleContext.cs:** mult + vision statics + reset.
- **BattleUnit.cs:** capture + apply mults in `Init/DoAttack/TakeDamage`.
- **UIManager.cs:** 4-arg handler + Mana label; all UX additions in §1.10; `OnTileSelected` routing branch.
- **CameraController.cs:** `InputLocked` guard.

### 2.9 Risks (carried forward for audit)
1. `OnResourcesChanged` arity churn — atomic commit, 8 sites.
2. No save/load — in-memory only (whole game is).
3. Must NOT permanently mutate shared `UnitData` in combat (transient mults only).
4. Slot world-pos math coupled to pointy-top convention — derive from `WorldPoly` to stay safe.
5. Global-limit counts UnderConstruction to avoid over-queue (single-threaded, safe).
6. Battle-bonus locality (attacking territory vs empire-wide) is a balance decision — document for player.
7. Coroutine cancel correctness — re-check state each iteration.
8. (UX) Routing collision with TerritoryInspector + group-rep-vs-clicked-tile — needs `LastClickedTile`.
9. (UX) World-anchored Manage icon must divide by `_canvas.scaleFactor`.
10. (UX) 6 buildings on R=2.5 hex is tight; verify no overlap with dashed spokes / resource icons.
