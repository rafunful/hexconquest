# P1 Click-Arbitration / Banner Spec (design agent output, 2026-06-24)

## 0. Established from code
- Camera: ortho, Euler(50,45,0), pos(-94,159,-94)→origin. Ray dir ≈(0.454,-0.766,0.454). Camera in −X/−Z (SW) octant looking +X/+Z. For every hex: near edge (lowest on screen)=−X/−Z, far edge (highest)=+X/+Z. +Y raises screen projection upward.
- Settlement/castle visuals carry NO colliders (BuildMesh/AddPrim strip them, BuildingArt.cs:114,337). On a settled hex the only ray targets are hex MeshCollider slab (BuildHitSlab y −0.05…+0.15, full footprint) and army ArmyClickZone SphereCollider (CharacterMover.SpawnAt center y0.35 r0.60 on root +0.55 → world center ≈y0.9, spans y0.3…1.5). Sphere is nearer camera than slab → Unity single-pick OnMouseDown always returns it = the bug.
- Click routing today: HexTile.OnMouseDown→GameManager.OnTileClicked; ArmyClickHandler.OnMouseDown→SelectArmy. GameManager.Update does a 2nd raycast only to decide ClearSelection (GetComponent bail-outs, lines 213-222). TerritoryGroup has no collider (dead GetComponent check); group clicks arrive via HexTile→OnTileClicked→OnGroupClicked.
- No custom layers anywhere; all on Default.

## 1. Recommended: HYBRID (C)
Centralize ALL click resolution in GameManager.Update via Physics.RaycastAll (A) AND redesign parked-army target into a small raised banner collider at the hex FAR (+X/+Z) corner (B).
- A mandatory: OnMouseDown delivers one collider (topmost pick) → GameManager can't see both banner+hex; only RaycastAll gives full hit set for deterministic priority. Deletes fragile double-raycast/GetComponent dance.
- B needed + WHERE: settlement clickable surface = hex center (palace mesh, low Y). Center click ray arrives from −X/−Z & above. A raised collider on the NEAR (−X/−Z) half lies on the incoming ray → shadows center clicks (worst spot). A raised collider on FAR (+X/+Z) corner sits beyond center along ray → never occludes center; reads as flag planted at back, projects high on screen. So banner collider = +X/+Z, raised, small. Banner & settlement-center occupy DISJOINT screen regions → even naive nearest-hit is correct; A guarantees robustness across zoom/marching/two-armies.

## 2. Collider setup (all on Default layer; component-type test in arbitration suffices)
MARCHING/not-parked (unchanged): ArmyClickZone SphereCollider center(0,0.35,0) r0.60 ENABLED; sprite visible; no banner.
PARKED on settled/capital hex:
- ArmyClickZone SphereCollider enabled=false (never shadow slab again).
- Character sprite billboard ("Sprite" child) SetActive(false) — army represented by banner.
- Selection disc: keep (hex center y0.01, collider-free, never interferes) = "selected" cue.
- New ArmyBanner GO (built once, cached): parent=army root; position = world (+1,0,+1) dir, local offset normalize(1,0,1)*(BigRadius*0.62)≈(1.1,0,1.1) at far corner + pole height Y. Visual: thin pole Cube ~(0.05,1.4,0.05) + flag quad/cube ~(0.5,0.35,0.05) tinted ArmyColors[idx]; flag top ≈y1.7–1.9 must clear tallest roof (tune vs Capital V — the one visual knob). Collider: single BoxCollider on FLAG only size≈(0.55,0.45,0.15) ENABLED, small so screen box stays upper region disjoint from center. Component: ArmyBanner MonoBehaviour {int ArmyIndex} NO OnMouseDown (passive tag). Strip decorative sub-mesh colliders.
- Two armies same hex: offset by index — idx0 far corner normalize(1,0,1), idx1 normalize(1.4,0,0.6) (both +X/+Z far half ~60° apart) → distinct screen boxes.

## 3. Arbitration algorithm (GameManager.Update, replace lines 199-223)
Keep guards above (!GameplayEnabled, IsManaging block, TerritoryInspector.Instance!=null, PointerOverUI).
```
if(!Input.GetMouseButtonDown(0))return;
if(PointerOverUI())return;
Camera cam=Camera.main; if(cam==null)return;
Ray ray=cam.ScreenPointToRay(Input.mousePosition);
var hits=Physics.RaycastAll(ray,2000f);
if(hits.Length==0){ClearSelection();return;}
System.Array.Sort(hits,(a,b)=>a.distance.CompareTo(b.distance)); // nearest first
ArmyBanner banner=null; ArmyClickHandler army=null; HexTile tile=null;
foreach(var h in hits){
  if(banner==null){var b=h.collider.GetComponent<ArmyBanner>(); if(b!=null)banner=b;}
  if(army==null){var a=h.collider.GetComponent<ArmyClickHandler>(); if(a!=null)army=a;}
  if(tile==null){var t=h.collider.GetComponent<HexTile>(); if(t!=null)tile=t;}
}
if(_moveArmed){ if(tile!=null)OnTileClicked(tile); return; } // armed: only dest hex; ignore banner/army
if(banner!=null){SelectArmy(banner.ArmyIndex);return;} // do NOT open scroll
if(army!=null){SelectArmy(army.ArmyIndex);return;}
if(tile!=null){OnTileClicked(tile);return;} // settlement scroll/territory
ClearSelection();
```
Click flag→banner hit→SelectArmy (army still movable). Click body/center→flag box not under cursor→only tile→OnTileClicked→ capital branch (271-278, IsOwned&&HasCastle) opens scroll; owned non-capital→ownedManageable→OnOwnedHexClicked. Overlap at high zoom: banner nearer→wins→army (acceptable; settlement reachable everywhere flag isn't). IsManaging block (181-195)+BuildSlotMarker deleted with Develop flow; until then leave above resolver.

## 4. CharacterMover.SetParkedOnSettlement(int idx,bool parked)
Toggle in one call: (a) ArmyClickZone collider enabled=!parked, (b) character sprite active=!parked, (c) banner GO visibility (build-on-first-use), nothing else.
```
_parked[idx]=parked;
sphere=_armyRoots[idx].GetComponentInChildren<SphereCollider>(true); if(sphere)sphere.enabled=!parked;
if(_animators[idx])_animators[idx].gameObject.SetActive(!parked);
if(parked){ if(_banners[idx]==null)_banners[idx]=BuildBanner(_armyRoots[idx],idx); _banners[idx].SetActive(true);}
else if(_banners[idx])_banners[idx].SetActive(false);
```
Add bool[] _parked, GameObject[] _banners (size ARMY_COUNT). DespawnArmy: null _banners[idx], reset _parked[idx]=false. IsArmyParked(idx) getter optional. BuildBanner(root,idx)=pole+flag+BoxCollider+ArmyBanner per §2.

## 5. Edge cases
- Two armies same hex: distinct far-corner offsets → two disjoint boxes; center free between/below.
- Marching through settled hex: not parked (parked set only when order COMPLETES on settled hex), sprite+sphere active, no banner → select via sphere. _parked cleared at START of MoveArmy → relocating army instantly drops banner.
- Capital hex: capital branch (271-278) bypasses group-dedup, always re-fires OnTileSelected → clicking body reliably reopens scroll; banner separate higher far-corner target.
- Hover/move-path: keep HexTile.OnMouseEnter/Exit (721-737) for hex-name + PreviewMovePath. Hovering flag → hex OnMouseExit → outline clears (acceptable). Optional ArmyBanner.OnMouseEnter for army name. Move-path unaffected (active army source=CurrentTile; hovering dest hex drives PreviewMovePath via hex collider).
- Dismiss-on-click-elsewhere: terminal ClearSelection() (no hit) + OnTileClicked on non-owned hex preserve current semantics. Old "bail-out double-clear" checks gone (single-path routing).
- Zoomed out: flag box tiny but RaycastAll+nearest-banner resolves; settlement = large remaining region.

## 6. Required input-code changes (method-by-method)
1. GameManager.Update — replace 199-223 with §3 resolver; remove dead GetComponent<TerritoryGroup>/<ArmyClickHandler>/<HexTile> "don't clear" checks.
2. HexTile.OnMouseDown (711-715) — DELETE/no-op. Routing now only from central resolver. Keep OnMouseEnter/Exit.
3. ArmyClickHandler.OnMouseDown (14-18) — DELETE. Becomes passive index tag.
4. New ArmyBanner MonoBehaviour: public int ArmyIndex; Init(int). No OnMouseDown.
5. CharacterMover — add SetParkedOnSettlement, _parked[], _banners[], BuildBanner; update DespawnArmy.
6. GameManager parked-state call sites:
   - MoveArmy (377): at start call _mover.SetParkedOnSettlement(idx,false) — leaving un-parks.
   - MoveArmy completion lambda (389-393) + OccupyCurrent/StartOccupyCurrent + Found Capital + harvest-return + conquest completion: after setting CurrentTile/IsBusy=false call RefreshParked(idx)=_mover.SetParkedOnSettlement(idx,!army.IsBusy && IsSettled(army.CurrentTile)); IsSettled(t)=t!=null&&(t.HasCastle||t.HasSettlement()).
   - On settlement built/upgraded on a hex: if idle army CurrentTile==that hex, RefreshParked so banner appears w/o moving.
   - SelectArmy unchanged (disc valid while parked).
Keeps OnTileClicked/SelectArmy/MoveArmy/IsMoveArmed/ConfirmMove/UI events intact; only change = central resolver decides army-vs-settlement + parked target moved to far-corner flag.

## AUDIT RESOLUTIONS (folded 2026-06-24 — OVERRIDE conflicting text above)
- **B1 HasSettlement() doesn't exist (won't compile):** define `IsSettled(t) = t!=null && (t.HasCastle || t.WholeHexBuilt)` where WholeHexBuilt = `WholeHexState==SlotState.Built` (the new whole-hex Town/Keep/Capital). Do NOT use HasAnyBuilding() (true for single district slots — districts are being removed anyway). Parking is for WHOLE-HEX settlements/capital only.
- **B2 ArmyClickHandler.ArmyIndex is private (won't compile):** add `public int ArmyIndex => _armyIndex;` to ArmyClickHandler (it's currently private _armyIndex set via Init).
- **B3 + m2 initial army never parked + FoundCapital flow:** THIS interacts with the P1 start-flow change. New P1 start = own nothing, 2 armies spawn on NEUTRAL land (NOT parked — correct, no settlement under them). When the **Found Capital** action completes (builds Capital I on the active army's hex), THAT is where we `SetParkedOnSettlement(idx,true)` for the founding army. So: no park at Start (armies on neutral land); park on Found-Capital completion; the old "capital pre-placed in Start → park Army 0" is moot because we're removing pre-placement. If for any reason an army begins idle on a settled hex, RefreshParked covers it.
- **M1 un-park missed on 3 relocation paths:** un-park at EVERY relocation, not just MoveArmy. Chokepoint approach: call `SetParkedOnSettlement(idx,false)` at the start of MoveArmy/HarvestResource/OccupyTerritory(StartOccupyCurrent)/BattleTerritory (all call _mover.MoveAlongPath ~lines 531/760/580/377). On each path's COMPLETION (incl. harvest return leg HarvestCoroutine ~560-564 setting CurrentTile=CastleTile), call RefreshParked(idx). Banner is parented to army root → if not un-parked it floats invisibly across map.
- **M2 banner unconditional priority (contradicts nearest-hit):** the resolver must NOT fire on banner whenever ANY banner is in the hit set. Honor the distance sort: act on banner ONLY if it is the nearest gameplay collider (or its hex == hex under cursor). Implement by tracking nearest-hit order and comparing banner.distance vs tile.distance.
- **M3 cross-hex occlusion (verify in-engine):** ray math confirms far-corner banner (raised y≈1.8) projects onto the +X/+Z NEIGHBOR's near-rim screen region (lands ~1.47WU into neighbor). Same-hex center is SAFE (verified — center ray descends below ground before reaching raised far corner) and neighbor center/far content SAFE. Risk = neighbor near-rim misclick, mitigated by fixing M2 + keeping flag SMALL and LOW. **Must verify in headless/GUI capture.**
- **m1 two-army offset wrong (~22° not 60°, flags nearly touch):** widen split to `normalize(1,0,0.4)` vs `normalize(0.4,0,1)` (~45° apart). Footprint OK (1.55+0.275 < 2.5).
- **m3 settlement removed while parked:** guard — on CancelWholeHexBuild / SetOwned(false)/ClearAllSlots, if an army is parked there call SetParkedOnSettlement(idx,false). Low risk in current PvE but add the guard.
- **m4 flag height vs capital spire:** capital castle central keep reaches world y≈2.4 (> flag 1.9) but far-corner placement (r1.55) sits among shorter corner towers (~y0.95) so 1.7-1.9 clears them. Confirm pole doesn't intersect a corner tower in-engine. Whole-hex Town/City shorter (~y0.8) fine.
- **VERIFIED CORRECT (no change):** all line numbers (Update 199-223, capital branch 271-278, MoveArmy 377/389-393, bail-outs 213-222, IsManaging 181-195, PointerOverUI 81-83, _moveArmed 398/254); CharacterMover sphere center(0,0.35,0) r0.60, root TileTop+0.55, ArmyColors, "Sprite" child, ARMY_COUNT=2, DespawnArmy 144-160; HexTile OnMouseDown 711-715, OnMouseEnter/Exit 721-737, BuildHitSlab y−0.05..0.15; building/sprite colliders stripped (BuildingArt 114/337, DirectionalSpriteAnimator no collider, selection disc collider destroyed) → settled hex exposes only {slab,sphere,banner}; removing both OnMouseDown safe (OnTileClicked only caller is HexTile:714; SelectArmy still called by UIManager:851); TerritoryInspector sets Camera.main null → cam==null guard covers it; TerritoryGroup has no collider (dead check at 219 safe to remove); SuppressVisuals dead code.
- **Fix order:** B1,B2 (compile) → B3+M1 (park lifecycle, else bug unfixed) → M2 (priority) → M3/m1 (geometry, verify in-engine) → minors.
