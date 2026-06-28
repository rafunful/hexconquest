using UnityEngine;
using System;
using System.Collections;
using System.Collections.Generic;

/// <summary>
/// Central state machine.  Supports two fully independent armies (Army 0 = blue, Army 1 = orange).
/// The "active" army is the one that receives orders from the territory popup.
///
/// P1 overhaul: districts removed; a hex holds at most one whole-hex SETTLEMENT
/// (Town / Keep / Capital tree, 5 tiers each). Capital is FOUNDED by the player, not
/// pre-placed. Economy is an occupancy-scaled tick (People ↔ Housing) with Keep upkeep;
/// see docs/P1_DESIGN_economy.md. All numbers live in SettlementData (server-portable).
/// </summary>
[DefaultExecutionOrder(-50)]
public class GameManager : MonoBehaviour, IRealmQuery
{
    public static GameManager Instance { get; private set; }

    // ── IRealmQuery (render-free seam for RealmSim) ─────────────────────────────
    // Sim reads the live world/army state through these; order matches the old
    // AggregateRealm/GrowSettlements walks (owned groups, then their members).
    IEnumerable<IRealmTile> IRealmQuery.OwnedTiles()
    {
        foreach (var grp in _grid.AllGroups())
        {
            if (!grp.IsOwned) continue;
            foreach (var m in grp.Members) yield return m;
        }
    }
    IReadOnlyList<IArmyView> IRealmQuery.Armies()      => _armies;
    int                      IRealmQuery.LivingMageCount()  => LivingMageCount();
    int                      IRealmQuery.LivingHumanCount() => LivingHumanCount();

    // ── Player ────────────────────────────────────────────────────────────────
    public string PlayerName    { get; private set; } = "";

    // ── Realm economy simulation (lifted out of GameManager) ────────────────────
    // RealmSim owns the resource + population state; GameManager exposes it through the
    // forwarding properties below so the public surface (and every existing reader/writer)
    // is unchanged. Constructed + event-wired in Awake.
    RealmSim _sim;

    public int    Food  { get => _sim.Food;  private set => _sim.Food  = value; }
    public int    Wood  { get => _sim.Wood;  private set => _sim.Wood  = value; }
    public int    Stone { get => _sim.Stone; private set => _sim.Stone = value; }
    public int    Gold  { get => _sim.Gold;  private set => _sim.Gold  = value; }   // money currency — produced by settlements, pays upgrades
    public int    Mana  { get => _sim.Mana;  private set => _sim.Mana  = value; }   // magic pool — fed by Magic Towers (R3); 0 for now
    // R6 — Metal is the 6th resource (Mine extractor). NOT carried by OnResourcesChanged (5-arg, kept
    // stable for UIManager); UIManager reads gm.Metal on the refresh that event still triggers each tick.
    public int    Metal { get => _sim.Metal; private set => _sim.Metal = value; }

    // ── Population / military capacity (P1) ─────────────────────────────────────
    public const int ARMY_CAP_BASE = 12;
    const int   MIN_CORE_POP = 1;   // capital pop floor — used by FoundCapitalCoroutine (growth/emigrate now live in RealmSim)

    // feature 3 — unified settlement build/upgrade timings (capital founding stays instant, feature 1).
    const float SETTLE_BUILD_SECONDS   = 3f;   // a NEW Town/Keep settlement
    const float SETTLE_UPGRADE_SECONDS = 5f;   // a tier upgrade (N→N+1)

    public int People  { get => _sim.People;  private set => _sim.People  = value; }
    public int PopCap  { get => _sim.PopCap;  private set => _sim.PopCap  = value; }
    public int ArmyCap { get => _sim.ArmyCap; private set => _sim.ArmyCap = value; }

    // ── R4: mage population pool (separate from human People) ────────────────────
    /// <summary>Mage-population pool = floor(TotalPopulation / 100). Mages are raised from this.</summary>
    public int MagePop { get => _sim.MagePop; private set => _sim.MagePop = value; }
    /// <summary>Mage-pop currently consumed by living mages across all armies.</summary>
    public int MagePopUsed => _sim.MagePopUsed;
    /// <summary>R4 fix: total human population = settlement civilians (People) + living human SOLDIERS.
    /// Spec "raised units count in population": the 10% army cap is off this total (so recruiting a
    /// civilian into the army is pop-neutral and the cap doesn't shrink). People stays civilian-only
    /// for occupancy-scaled income (soldiers don't work settlements).</summary>
    public int TotalPopulation => _sim.TotalPopulation;
    /// <summary>R5 — legacy alias (now == MobilizableMen). Kept so old readers don't break.</summary>
    public int MaxRaisable => _sim.MaxRaisable;
    /// <summary>R5 — HARD cap on total fielded soldiers (men) across all armies = floor(8% of TotalPopulation).</summary>
    public int MobilizableMen => _sim.MobilizableMen;

    // ── R5: regiment slots (≤5). Starts at 1; the Military research tree raises it later via the
    // single injection point _regimentSlots (kept private; SetRegimentSlots is the future hook). ──
    public const int MAX_REGIMENTS = 5;
    int _regimentSlots = 1;
    /// <summary>How many regiment slots are currently unlocked (1..5).</summary>
    public int RegimentSlots => Mathf.Clamp(_regimentSlots, 1, MAX_REGIMENTS);
    /// <summary>R5 injection point for the future research layer to unlock slots (clamped 1..5).</summary>
    public void SetRegimentSlots(int n) => _regimentSlots = Mathf.Clamp(n, 1, MAX_REGIMENTS);

    // ── R5: army count (≤5 map tokens). Starts at 1; the Military research tree raises it later via
    // SetArmySlots (the SINGLE injection point). Buildings NEVER grant army slots — this is a
    // DIFFERENT axis from _regimentSlots (per-army type-regiment cap). Don't conflate the two. ──
    public const int MAX_ARMIES = 5;
    int _armySlots = 1;
    /// <summary>How many army tokens are currently unlocked (1..5).</summary>
    public int ArmySlots => Mathf.Clamp(_armySlots, 1, MAX_ARMIES);
    /// <summary>R5 research's single injection point to unlock more armies (clamped 1..5). Buildings
    /// NEVER call this. Materialises any newly-unlocked army slots as empty + unplaced armies.</summary>
    public void SetArmySlots(int n)
    {
        int old = ArmySlots;
        _armySlots = Mathf.Clamp(n, 1, MAX_ARMIES);
        for (int i = old; i < ArmySlots; i++)
            if (_armies[i] == null) _armies[i] = new ArmyData(i);
        OnArmiesChanged?.Invoke();
    }
    // R5 — recruits muster for 5s before joining a regiment; track pending MEN (not units) so
    // rapid Raise taps can't bust the 8% men cap / mage pool, and reserve a new-regiment slot
    // per army so musters can't open more than RegimentSlots regiments.
    int[] _pendingMenByArmy;
    int[] _pendingNewRegByArmy;
    int   _pendingHumanMen, _pendingMageMen;
    /// <summary>Keeps temporarily deactivated this tick because the realm can't feed them.</summary>
    public int StarvingKeeps { get => _sim.StarvingKeeps; private set => _sim.StarvingKeeps = value; }

    public bool CapitalFounded { get; private set; }

    // ── Per-army state ────────────────────────────────────────────────────────
    public class ArmyData : IArmyView
    {
        public HexTile       CurrentTile;
        public bool          IsBusy;
        public readonly int  Index;
        public List<UnitData> Units = new List<UnitData>();
        public bool IsAlive => Units.Exists(u => u.IsAlive);
        public bool    IsCamped;       // temporary camp established
        public HexTile CampTile;       // tile the camp sits on
        public ArmyData(int idx) { Index = idx; }

        // ── R5 — regiment aggregates (Units IS the ≤5 regiment list) ──
        /// <summary>Total soldiers across all living regiments (the 8% mobilizable cap counts this).</summary>
        public int TotalMen
        {
            get { int n = 0; foreach (var u in Units) if (u.IsAlive) n += u.Men; return n; }
        }
        /// <summary>Number of living regiments (≤5 slots).</summary>
        public int RegimentCount
        {
            get { int n = 0; foreach (var u in Units) if (u.IsAlive) n++; return n; }
        }
        /// <summary>Slowest living regiment's map-move speed (army moves at its slowest); 1 if empty.</summary>
        public float ArmyMapSpeed
        {
            get
            {
                float min = float.MaxValue;
                foreach (var u in Units)
                    if (u.IsAlive && u.MapMoveSpeed < min) min = u.MapMoveSpeed;
                return min == float.MaxValue ? 1f : min;
            }
        }

        // ── IArmyView (render-free seam for RealmSim) ──
        bool                     IArmyView.IsBusy      => IsBusy;
        bool                     IArmyView.IsAlive     => IsAlive;
        IRealmTile               IArmyView.CurrentTile => CurrentTile;
        IReadOnlyList<IUnitView> IArmyView.Units       => Units;
    }

    private ArmyData[] _armies = new ArmyData[MAX_ARMIES];

    public int      ActiveArmyIndex { get; private set; } = 0;
    public ArmyData ActiveArmy      => _armies[ActiveArmyIndex];

    /// <summary>True if the currently selected army is busy (used by UI guards).</summary>
    public bool ArmyBusy => ActiveArmy?.IsBusy ?? false;

    public ArmyData GetArmy(int idx) => _armies[idx];

    // ── Map refs ──────────────────────────────────────────────────────────────
    private HexGrid        _grid;
    private CharacterMover _mover;

    public HexTile        CastleTile     { get; private set; }
    public HexTile        SelectedTile   { get; private set; }
    public TerritoryGroup SelectedGroup  { get; private set; }
    public LakeBody       SelectedLake   { get; private set; }

    /// <summary>The literal hex from the last OnTileClicked (not the group representative).</summary>
    public HexTile        LastClickedTile { get; private set; }

    /// <summary>Legacy flag (Develop flow removed). Kept false; retained for any external guard.</summary>
    public bool           IsManaging      { get; set; }

    // ── Gameplay gate ─────────────────────────────────────────────────────────
    public bool GameplayEnabled { get; private set; }

    // ── Wall ──────────────────────────────────────────────────────────────────
    public enum WallState { NotBuilt, UnderConstruction, Built }
    public WallState CurrentWallState { get; private set; } = WallState.NotBuilt;

    // ── Events ────────────────────────────────────────────────────────────────
    public event Action<HexTile>           OnTileSelected;
    public event Action                    OnSelectionCleared;
    public event Action<int, int, int, int, int> OnResourcesChanged;   // food, wood, stone, gold, mana
    public event Action<int, int, int>     OnPopulationChanged;   // people, popCap, armyCap
    public event Action<WallState, int>    OnWallStateChanged;    // state, countdown secs
    public event Action<HexTile>           OnTerritoryOccupied;
    public event Action<int>               OnArmySelected;        // armyIndex
    public event Action<HexTile>           OnOwnedHexClicked;     // owned empty hex → settlement chooser
    public event Action                    OnAwaitingCapitalSite; // start of game → prompt to pick a capital site
    public event Action<HexTile>           OnCapitalSitePicked;   // valid pre-capital hex clicked (null = clear button)
    public event Action<HexTile>           OnHexHovered;          // hex under cursor (null = none)
    public event Action<HexTile, int>      OnMoveConfirmRequested; // move target + estimated seconds
    public event Action<int, bool>         OnArmyCampChanged;     // armyIndex, isCamped
    // settlement build/upgrade state change: hex, kind, tier, state, countdown secs
    public event Action<HexTile, SettleKind, int, SlotState, int> OnSettlementChanged;
    // R2 — a settlement's internal buildings changed (built/upgraded/finished) → UI refresh
    public event Action<HexTile>           OnBuildingsChanged;
    // R3 — an owned hex's inner-plot structures changed (built/upgraded/finished) → UI refresh
    public event Action<HexTile>           OnStructuresChanged;
    // R4 — an army's unit roster changed (raise/disband/death) → army-management UI refresh
    public event Action                    OnArmiesChanged;
    // R5 — research state changed (started / progressed / completed) → tech-tree UI refresh
    public event Action                    OnResearchChanged;

    static bool PointerOverUI() =>
        UnityEngine.EventSystems.EventSystem.current != null &&
        UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject();

    // feature 8 — region highlight state. _highlightGroup is the territory currently outlined in
    // light-blue; _highlightSticky marks a CLICK highlight (persists while hovering empty space),
    // vs a transient HOVER highlight (cleared the moment the cursor leaves a region).
    private TerritoryGroup _highlightGroup;
    private bool           _highlightSticky;

    public void NotifyHexHover(HexTile tile)
    {
        OnHexHovered?.Invoke(tile);

        // feature 8 — hovering a large hex highlights its whole TerritoryGroup (transient).
        // Hovering nothing/non-region drops a hover highlight but keeps a clicked (sticky) one.
        var g = tile != null ? tile.Group : null;
        if (g != null) SetHighlightGroup(g, sticky: false);
        else if (!_highlightSticky) SetHighlightGroup(null, sticky: false);
    }

    /// <summary>feature 8 — outline a single TerritoryGroup in light-blue (clearing any previous).
    /// Only touches renderers when the highlighted group actually changes (kept cheap).</summary>
    void SetHighlightGroup(TerritoryGroup group, bool sticky)
    {
        if (_highlightGroup == group)
        {
            _highlightSticky = sticky || _highlightSticky;   // a click over the same group makes it stick
            if (sticky) _highlightGroup?.SetHighlighted(true, true);  // restyle hover→sticky in place
            return;
        }
        if (_highlightGroup != null) _highlightGroup.SetHighlighted(false);
        _highlightGroup  = group;
        _highlightSticky = sticky;
        if (group != null) group.SetHighlighted(true, sticky);
    }

    // ── Lifecycle ─────────────────────────────────────────────────────────────

    void Awake()
    {
        if (Instance != null) { Destroy(gameObject); return; }
        Instance = this;

        // Realm economy sim owns resources/population; forward its change events to ours.
        _sim = new RealmSim(this);
        _sim.ResourcesChanged  += (f, w, s, g, m)  => OnResourcesChanged?.Invoke(f, w, s, g, m);
        _sim.PopulationChanged += (p, pc, ac)       => OnPopulationChanged?.Invoke(p, pc, ac);

        _grid  = FindFirstObjectByType<HexGrid>();
        _mover = FindFirstObjectByType<CharacterMover>();

#if !UNITY_EDITOR
        Screen.orientation = ScreenOrientation.LandscapeLeft;
#endif
        Application.targetFrameRate = 60;
        SetupCamera();
        SetupLighting();
    }

    static void SetupLighting()
    {
        if (FindFirstObjectByType<Light>() == null)
        {
            var go    = new GameObject("Sun");
            var light = go.AddComponent<Light>();
            light.type      = LightType.Directional;
            light.color     = new Color(1f, 0.97f, 0.88f);
            light.intensity = 1.15f;
            go.transform.rotation = Quaternion.Euler(50f, -35f, 0f);
        }
        RenderSettings.ambientMode  = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.58f, 0.60f, 0.64f);
    }

    void Start()
    {
        // New game: NO capital, NO armies yet. The player picks a passable hex to FOUND the
        // capital; the two armies spawn on adjacent land only AFTER founding (start-flow).
        // ⟨calibrate⟩ raised starting seed so an early player can train a meaningful regiment (100+ men)
        // alongside the lowered per-man recruit costs (see CostOf). Mana seeded so a small mage regiment
        // is affordable while staying the Mana sink.
        Food = 1200; Wood = 1200; Stone = 600; Gold = 800; Mana = 400;
        Metal = 300;   // ⟨calibrate⟩ R6 starting Metal seed (6th resource; Mine extractor adds more)
        OnResourcesChanged?.Invoke(Food, Wood, Stone, Gold, Mana);
        OnPopulationChanged?.Invoke(People, PopCap, ArmyCap);

        StartCoroutine(IncomeCoroutine());
        StartCoroutine(ResearchCoroutine());   // R5 — per-frame research timer (decoupled from the 5s tick)
        OnAwaitingCapitalSite?.Invoke();   // UI shows "Select a hex to found your capital"
    }

    void Update()
    {
        if (!GameplayEnabled) return;
        // Territory inspector runs its own camera (disables main) — skip map raycasts.
        if (TerritoryInspector.Instance != null) return;
        // R3 — while drilled into a hex managing its plots, the overlay owns the clicks.
        if (HexManageController.IsManaging) return;
        if (!Input.GetMouseButtonDown(0)) return;
        if (PointerOverUI()) return;

        Camera cam = Camera.main;
        if (cam == null) return;

        Ray ray = cam.ScreenPointToRay(Input.mousePosition);
        var hits = Physics.RaycastAll(ray, 2000f);
        if (hits.Length == 0) { ClearSelection(); return; }
        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));   // nearest first

        // Classify nearest of each kind, remembering distance for priority (audit M2).
        ArmyBanner       banner = null; float bannerDist = float.MaxValue;
        ArmyClickHandler army   = null; float armyDist   = float.MaxValue;
        HexTile          tile   = null; float tileDist   = float.MaxValue;
        foreach (var h in hits)
        {
            if (banner == null) { var b = h.collider.GetComponent<ArmyBanner>();       if (b != null) { banner = b; bannerDist = h.distance; } }
            if (army   == null) { var a = h.collider.GetComponent<ArmyClickHandler>(); if (a != null) { army   = a; armyDist   = h.distance; } }
            if (tile   == null) { var t = h.collider.GetComponent<HexTile>();          if (t != null) { tile   = t; tileDist   = h.distance; } }
        }

        // Move armed → only a destination hex matters; ignore banners/armies.
        if (_moveArmed)
        {
            if (tile != null) OnTileClicked(tile);
            return;
        }

        // Banner selects its army ONLY if it is the nearest gameplay target (audit M2):
        // a banner that merely clips the ray must not hijack a closer settlement click.
        if (banner != null && bannerDist <= tileDist + 0.01f) { SelectArmy(banner.ArmyIndex); return; }
        if (army   != null && armyDist   <= tileDist + 0.01f) { SelectArmy(army.ArmyIndex);   return; }
        if (tile   != null)
        {
            // feature 8 — clicking a hex/region highlights its TerritoryGroup in light-blue and
            // keeps it (sticky) until another region is hovered or clicked. Reuses this raycast's
            // hit (no second route). null Group (lake/loose hex) simply clears the sticky highlight.
            SetHighlightGroup(tile.Group, sticky: tile.Group != null);
            OnTileClicked(tile);
            return;
        }
        ClearSelection();
    }

    // ── Army selection ────────────────────────────────────────────────────────

    public void SelectArmy(int idx)
    {
        if (idx < 0 || idx >= ArmySlots || _armies[idx] == null) return;
        ActiveArmyIndex = idx;
        for (int i = 0; i < _armies.Length; i++)
            _mover.SetArmySelected(i, i == idx);
        OnArmySelected?.Invoke(idx);
    }

    // ── Name entry ────────────────────────────────────────────────────────────

    public void SetPlayerName(string name)
    {
        PlayerName      = name.Trim();
        GameplayEnabled = true;
    }

    // ── Tile selection ────────────────────────────────────────────────────────

    public void OnTileClicked(HexTile tile)
    {
        if (!GameplayEnabled) return;
        LastClickedTile = tile;

        // Pre-capital: a click picks the prospective capital site. Valid hex → UI shows the
        // "Found Capital Here" button; invalid (water/mountain/impassable) → clears it.
        if (!CapitalFounded)
        {
            OnCapitalSitePicked?.Invoke(CanFoundCapital(tile) ? tile : null);
            return;
        }

        // Move mode armed → clicking a passable hex asks for travel-time confirmation.
        if (_moveArmed)
        {
            if (tile.IsPassable && tile != ActiveArmy.CurrentTile)
            {
                _moveArmed = false;
                OnMoveConfirmRequested?.Invoke(tile, EstimateTravelSeconds(tile));
            }
            return;
        }

        // Lake tile → select the whole lake body
        if (tile.LakeBody != null) { OnLakeBodyClicked(tile.LakeBody); return; }

        // Capital or any built/under-construction settlement → open the settlement scroll.
        if (tile.IsOwned && tile.HasSettlement)
        {
            ClearSelection();
            SelectedGroup = tile.Group;
            if (tile.Group != null) tile.Group.SetSelected(true);
            SelectedTile = tile;
            OnTileSelected?.Invoke(tile);   // UIManager opens settlement/upgrade scroll
            return;
        }

        bool ownedEmpty = tile.IsOwned && !tile.HasSettlement && tile.IsPassable && tile.LakeBody == null;

        if (tile.Group != null)
        {
            if (ownedEmpty)
            {
                ClearSelection();
                SelectedGroup = tile.Group;
                tile.Group.SetSelected(true);
                SelectedTile = tile;
                OnOwnedHexClicked?.Invoke(tile);   // → settlement chooser (Town / Keep)
            }
            else
            {
                OnGroupClicked(tile.Group);
            }
            return;
        }

        if (SelectedTile == tile) return;
        ClearGroupSelection();
        if (SelectedTile != null) SelectedTile.SetSelected(false);
        SelectedTile = tile;
        tile.SetSelected(true);
        OnTileSelected?.Invoke(tile);
        if (ownedEmpty) OnOwnedHexClicked?.Invoke(tile);
    }

    public void OnLakeBodyClicked(LakeBody lake)
    {
        if (!GameplayEnabled) return;
        if (SelectedLake == lake) return;
        ClearSelection();
        SelectedLake = lake;
        lake.SetSelected(true);
        SelectedTile = lake.GetRepresentativeTile();
        if (SelectedTile != null) OnTileSelected?.Invoke(SelectedTile);
    }

    public void OnGroupClicked(TerritoryGroup group)
    {
        if (!GameplayEnabled) return;
        if (SelectedGroup == group) return;
        ClearSelection();
        SelectedGroup = group;
        group.SetSelected(true);
        SelectedTile = group.GetRepresentativeTile();
        OnTileSelected?.Invoke(SelectedTile);
    }

    public void ClearSelection()
    {
        ClearGroupSelection();
        ClearLakeSelection();
        if (SelectedTile != null)
        {
            SelectedTile.SetSelected(false);
            SelectedTile = null;
        }
        OnSelectionCleared?.Invoke();
    }

    void ClearGroupSelection()
    {
        if (SelectedGroup != null) { SelectedGroup.SetSelected(false); SelectedGroup = null; }
    }

    void ClearLakeSelection()
    {
        if (SelectedLake != null) { SelectedLake.SetSelected(false); SelectedLake = null; }
    }

    public bool IsGroupAdjacentToOwnedTerritory(TerritoryGroup targetGroup)
    {
        var ownedSet = new HashSet<HexTile>();
        foreach (var g in _grid.AllGroups())
            if (g.IsOwned)
                foreach (var m in g.Members)
                    ownedSet.Add(m);
        foreach (var defHex in targetGroup.Members)
            foreach (var nb in defHex.Neighbors)
                if (ownedSet.Contains(nb))
                    return true;
        return false;
    }

    // ── Found Capital (P1 start flow) ───────────────────────────────────────────

    private bool _founding;   // set the instant founding begins (guards against double-found)

    /// <summary>True if <paramref name="hex"/> is a legal capital site (passable, not mountain/water).</summary>
    public bool CanFoundCapital(HexTile hex)
    {
        return GameplayEnabled && !CapitalFounded && !_founding
               && hex != null && hex.IsPassable && !hex.IsMountain && hex.LakeBody == null;
    }

    /// <summary>Found Capital I on the chosen hex (feature 1: INSTANT — zero build delay);
    /// claims it, then spawns the 2 armies adjacent.</summary>
    public void FoundCapital(HexTile hex)
    {
        if (!CanFoundCapital(hex)) return;
        _founding = true;
        // feature 1: the capital is founded with ZERO build time (no construction wait).
        hex.SetSettlementConstruction(SettleKind.Capital, 1, 0f);
        OnCapitalSitePicked?.Invoke(null);   // hide the Found-Capital button
        OnSettlementChanged?.Invoke(hex, SettleKind.Capital, 1, SlotState.UnderConstruction, 0);
        StartCoroutine(FoundCapitalCoroutine(hex));
    }

    IEnumerator FoundCapitalCoroutine(HexTile tile)
    {
        // feature 1: no wait — the loop below is a no-op (SettleTimeRemaining == 0), so the
        // capital completes in the same frame founding begins.
        float t = tile.SettleTimeRemaining;
        while (t > 0f) { tile.SettleTimeRemaining = t; t -= Time.deltaTime; yield return null; }

        tile.SetSettlementBuilt(1, isNewSettlement: true);   // builds the Capital visual + HasCastle
        GrantStarterWalls(tile);                             // feature 2 — free Walls L1
        CapitalFounded = true;
        CastleTile = tile;

        // Claim the territory; pin the castle to THIS tile (not the group centroid).
        if (tile.Group != null) { tile.Group.SetOwned(true); tile.Group.SetCastle(true, tile); }
        else                    { tile.SetOwned(true);       tile.SetCastle(true); }

        // R1 — seed the starting populace into the CAPITAL TILE's own pool (People is now derived).
        tile.SetSettlePopulation(Mathf.Max(tile.SettlePopulation, MIN_CORE_POP * 3));
        _grid.RefreshOwnershipBorder();
        OnSettlementChanged?.Invoke(tile, SettleKind.Capital, 1, SlotState.Built, 0);
        OnTerritoryOccupied?.Invoke(tile);

        SpawnStartingArmies(tile);   // the single starting army is created empty + unplaced now

        // "Here's your capital" — glide the camera to the new capital + its armies.
        var cam = Camera.main;
        var cc  = cam != null ? cam.GetComponent<CameraController>() : null;
        cc?.FocusHex(tile, 18f, 0.7f);

        _founding = false;
        _sim.Recompute(CapitalFounded, CastleTile);

        // Open the capital scroll on the freshly founded tile.
        SelectedTile = tile;
        OnTileSelected?.Invoke(tile);
    }

    /// <summary>R5 — creates ONLY the single starting army (index 0), EMPTY and UNPLACED
    /// (CurrentTile==null). The army has no map token until the player first musters units, at which
    /// point it lazily places into the trained settlement's region (see RaiseCoroutine / Part B).
    /// Further armies (1..4) are unlocked by research via SetArmySlots.</summary>
    void SpawnStartingArmies(HexTile capital)
    {
        _armies[0] = new ArmyData(0);
        // R5: army starts EMPTY (0 men) and UNPLACED — no SpawnAt here. RefreshParked keeps it
        // invisible until units are trained AND it has been placed on a region tile.
        SelectArmy(0);
        RefreshParked(0);
    }

    // ── Settlements: build (tier 1) + upgrade ───────────────────────────────────

    public bool IsSettled(HexTile t) => t != null && (t.HasCastle || t.WholeHexBuilt);

    public bool CanBuildSettlement(SettleKind kind, HexTile hex)
    {
        if (!GameplayEnabled || hex == null) return false;
        if (!hex.IsOwned || !hex.IsPassable || hex.LakeBody != null) return false;   // IsWall excluded by IsPassable
        if (hex.HasSettlement) return false;
        if (hex.HasAnyPlotStructure) return false;   // R3 — a developed (plots) hex can't also be settled
        // feature 6: Mine is RETIRED as a settlement kind — it now exists only as a land improvement
        // (StructureKind.Mine). No path may found a Mine settlement; only Town/Keep are buildable here.
        if (kind != SettleKind.Town && kind != SettleKind.Keep) return false;
        if (hex.IsMountain) return false;                               // Town/Keep forbidden on mountains
        return CanAffordTier(EffectiveCost(kind, 1, hex));
    }

    /// <summary>Desert/Tundra cost ×1.5 (struct copy — never mutates the shared table).</summary>
    static float BiomeCostMult(BiomeType b) =>
        (b == BiomeType.Desert || b == BiomeType.Tundra) ? 1.5f : 1f;

    public SettlementTier EffectiveCost(SettleKind k, int tier, HexTile hex)
    {
        var t = Settlements.Get(k, tier);
        float m = hex != null ? BiomeCostMult(hex.Biome) : 1f;
        if (m != 1f)
        {
            t.CostFood  = Mathf.RoundToInt(t.CostFood  * m);
            t.CostWood  = Mathf.RoundToInt(t.CostWood  * m);
            t.CostStone = Mathf.RoundToInt(t.CostStone * m);
            t.CostGold  = Mathf.RoundToInt(t.CostGold  * m);
        }
        return t;
    }

    public void StartSettlement(SettleKind kind, HexTile hex)
    {
        if (!CanBuildSettlement(kind, hex)) return;
        var t1 = EffectiveCost(kind, 1, hex);
        Spend(t1);
        // feature 3 — a new settlement build takes 3s (overrides the per-tier table seconds).
        // R5 — Efficiency research cut applies to settlement builds too (was missed: dev_eff no-op'd here).
        float buildSecs = ScaledBuildSeconds(SETTLE_BUILD_SECONDS);
        hex.SetSettlementConstruction(kind, 1, buildSecs);
        OnSettlementChanged?.Invoke(hex, kind, 1, SlotState.UnderConstruction, Mathf.CeilToInt(buildSecs));
        StartCoroutine(SettlementBuildCoroutine(hex, kind, 1, isNewBuild: true));
    }

    public bool CanUpgradeSettlement(HexTile hex)
    {
        if (!GameplayEnabled || hex == null) return false;
        if (!hex.HasSettlement || hex.SettleState != SlotState.Built) return false;
        if (Settlements.IsMaxTier(hex.SettleTier)) return false;
        return CanAffordTier(EffectiveCost(hex.Settle, hex.SettleTier + 1, hex));
    }

    public void StartUpgrade(HexTile hex)
    {
        if (!CanUpgradeSettlement(hex)) return;
        int next = hex.SettleTier + 1;
        var nt   = EffectiveCost(hex.Settle, next, hex);
        Spend(nt);
        // feature 3 — a tier upgrade takes 5s (overrides the per-tier table seconds).
        // R5 — Efficiency research cut applies to settlement upgrades too.
        float upgSecs = ScaledBuildSeconds(SETTLE_UPGRADE_SECONDS);
        hex.SetSettlementUpgrading(next, upgSecs);
        OnSettlementChanged?.Invoke(hex, hex.Settle, next, SlotState.UnderConstruction, Mathf.CeilToInt(upgSecs));
        StartCoroutine(SettlementBuildCoroutine(hex, hex.Settle, next, isNewBuild: false));
    }

    // feature 7: isNewBuild distinguishes a brand-NEW settlement (seed StartPop) from a tier UPGRADE
    // (PRESERVE the grown SettlePopulation) — passed explicitly instead of inferring from the pool.
    IEnumerator SettlementBuildCoroutine(HexTile hex, SettleKind kind, int targetTier, bool isNewBuild)
    {
        while (hex.SettleState == SlotState.UnderConstruction && hex.SettleTimeRemaining > 0f)
        {
            OnSettlementChanged?.Invoke(hex, kind, targetTier, SlotState.UnderConstruction,
                                        Mathf.CeilToInt(hex.SettleTimeRemaining));
            hex.SettleTimeRemaining -= Time.deltaTime;
            yield return null;
        }
        if (hex.SettleState != SlotState.UnderConstruction) yield break;   // cancelled
        hex.SetSettlementBuilt(targetTier, isNewBuild);
        if (isNewBuild) GrantStarterWalls(hex);   // feature 2 — every new settlement gets free Walls L1
        OnSettlementChanged?.Invoke(hex, kind, targetTier, SlotState.Built, 0);

        // If an idle army is standing on this freshly-built settlement, raise its banner.
        for (int i = 0; i < _armies.Length; i++)
            if (_armies[i] != null && !_armies[i].IsBusy && _armies[i].CurrentTile == hex)
                RefreshParked(i);

        _sim.Recompute(CapitalFounded, CastleTile);
    }

    /// <summary>Abandon a settlement (escape hatch): removes upkeep, refunds nothing. Capital cannot be abandoned.</summary>
    public void AbandonSettlement(HexTile hex)
    {
        if (hex == null || !hex.HasSettlement || hex.Settle == SettleKind.Capital) return;
        // un-park any army standing here (its banner sits on the now-removed structure)
        for (int i = 0; i < _armies.Length; i++)
            if (_armies[i] != null && _armies[i].CurrentTile == hex)
                _mover.SetParkedOnSettlement(i, false);
        hex.ClearSettlement();
        OnSettlementChanged?.Invoke(hex, SettleKind.None, 0, SlotState.Empty, 0);
        _sim.Recompute(CapitalFounded, CastleTile);
    }

    bool CanAffordTier(SettlementTier t) =>
        Food >= t.CostFood && Wood >= t.CostWood && Stone >= t.CostStone && Gold >= t.CostGold;

    void Spend(SettlementTier t)
    {
        Food -= t.CostFood; Wood -= t.CostWood; Stone -= t.CostStone; Gold -= t.CostGold;
        OnResourcesChanged?.Invoke(Food, Wood, Stone, Gold, Mana);
    }

    // ── R2: settlement buildings — build (level 1) + upgrade ─────────────────────
    // Mirrors the settlement shell flow above, but on HexTile.Buildings (one of each kind,
    // slot-capped at hex.BuildingSlotCap). Costs are 5-resource (incl Gold + Mana).

    /// <summary>5-resource affordability for a building level (parallel to CanAffordTier).</summary>
    bool CanAffordBuilding(BuildingLevelDef d) =>
        Food >= d.CostFood && Wood >= d.CostWood && Stone >= d.CostStone
        && Gold >= d.CostGold && Mana >= d.CostMana;

    /// <summary>Spends a building level's 5-resource cost (parallel to Spend).</summary>
    void SpendBuilding(BuildingLevelDef d)
    {
        Food -= d.CostFood; Wood -= d.CostWood; Stone -= d.CostStone;
        Gold -= d.CostGold; Mana -= d.CostMana;
        OnResourcesChanged?.Invoke(Food, Wood, Stone, Gold, Mana);
    }

    /// <summary>feature 2 — grants a built, FREE Walls L1 to a freshly-created settlement (no cost,
    /// no build wait). Idempotent: only adds it when the shell has no Walls yet. The built building
    /// feeds defence aggregation exactly like a normally-built Walls L1 (SumBuildingDefence).</summary>
    void GrantStarterWalls(HexTile hex)
    {
        if (hex == null || hex.SettleState != SlotState.Built) return;
        if (hex.GetBuilding(BuildingKind.Walls) != null) return;   // never double-grant
        hex.Buildings.Add(new SettlementBuilding
        {
            Kind = BuildingKind.Walls, Level = 1, State = SlotState.Built, TimeRemaining = 0f,
        });
        OnBuildingsChanged?.Invoke(hex);
        _sim.Recompute(CapitalFounded, CastleTile);   // Walls add no econ, but keep aggregation in sync
    }

    public bool CanBuildBuilding(HexTile hex, BuildingKind kind)
    {
        if (!GameplayEnabled || hex == null) return false;
        if (!hex.IsOwned || hex.SettleState != SlotState.Built) return false;
        // kind must be offered by this shell (Mine→none, Town/Keep→universal, Capital→+capital)
        var avail = BuildingCatalog.AvailableFor(hex.Settle);
        bool offered = false;
        for (int i = 0; i < avail.Count; i++) if (avail[i] == kind) { offered = true; break; }
        if (!offered) return false;
        // R5 Stage 2 — research-gated kinds (Magic Tower / Embassy) aren't buildable until unlocked.
        if (!IsBuildingUnlocked(kind)) return false;
        // R5 — University is capital-only AND needs capital tier ≥ 3 (AvailableFor can't express a tier gate).
        if (kind == BuildingKind.University && hex.SettleTier < 3) return false;
        if (hex.GetBuilding(kind) != null) return false;          // one of each kind
        // feature 4 — no per-hex count cap; instead a realm-wide CONCURRENT-build limiter (USER DECISION a).
        if (AtBuildLimit) return false;                           // "build slots full" (surfaced by UI)
        return CanAffordBuilding(BuildingCatalog.Get(kind, 1));
    }

    public void StartBuilding(HexTile hex, BuildingKind kind)
    {
        if (!CanBuildBuilding(hex, kind)) return;
        var d = BuildingCatalog.Get(kind, 1);
        SpendBuilding(d);
        var b = new SettlementBuilding
        {
            Kind = kind, Level = 1, State = SlotState.UnderConstruction,
            TimeRemaining = ScaledBuildSeconds(d.BuildSeconds),   // R5 — Efficiency cut applied at the seed
        };
        hex.Buildings.Add(b);
        OnBuildingsChanged?.Invoke(hex);
        StartCoroutine(BuildingConstructionCoroutine(hex, b, 1));
    }

    public bool CanUpgradeBuilding(HexTile hex, BuildingKind kind)
    {
        if (!GameplayEnabled || hex == null || !hex.IsOwned || hex.SettleState != SlotState.Built) return false;
        var b = hex.GetBuilding(kind);
        if (b == null || b.State != SlotState.Built) return false;
        int next = b.Level + 1;
        // Prerequisite (R2): building level ≤ SettleTier. Effective max = min(MaxLevel, SettleTier).
        if (next > Mathf.Min(BuildingCatalog.MaxLevel(kind), hex.SettleTier)) return false;
        if (AtBuildLimit) return false;                          // R5 — concurrent-build limiter
        return CanAffordBuilding(BuildingCatalog.Get(kind, next));
    }

    public void StartUpgradeBuilding(HexTile hex, BuildingKind kind)
    {
        if (!CanUpgradeBuilding(hex, kind)) return;
        var b    = hex.GetBuilding(kind);
        int next = b.Level + 1;
        var d    = BuildingCatalog.Get(kind, next);
        SpendBuilding(d);
        b.State         = SlotState.UnderConstruction;
        b.TimeRemaining = ScaledBuildSeconds(d.BuildSeconds);   // R5 — Efficiency cut
        OnBuildingsChanged?.Invoke(hex);
        StartCoroutine(BuildingConstructionCoroutine(hex, b, next));
    }

    IEnumerator BuildingConstructionCoroutine(HexTile hex, SettlementBuilding b, int targetLevel)
    {
        _activeBuilds++;   // R5 — occupies a concurrent-build slot until it completes / cancels
        try
        {
            // R2 fix: also watch hex.SettleState — ClearSettlement/Abandon clears the buildings list
            // but does NOT flip this building's own State, so guarding on b.State alone let an
            // abandoned-mid-build building still complete and fire a spurious recompute on a dead hex.
            while (b.State == SlotState.UnderConstruction && b.TimeRemaining > 0f
                   && hex.SettleState == SlotState.Built)
            {
                b.TimeRemaining -= Time.deltaTime;
                yield return null;
            }
            if (b.State != SlotState.UnderConstruction || hex.SettleState != SlotState.Built)
                yield break;   // cancelled (shell abandoned/cleared mid-build)
            b.State = SlotState.Built;
            b.Level = targetLevel;
            _sim.Recompute(CapitalFounded, CastleTile);   // Housing buildings raise PopCap immediately
            OnBuildingsChanged?.Invoke(hex);
        }
        finally { _activeBuilds = Mathf.Max(0, _activeBuilds - 1); }
    }

    // ── R3: small-hex PLOT structures — drill-in + build (level 1) + upgrade ──────
    // Mirrors the R2 building flow, but on HexTile plots (one structure per inner small hex) of an
    // OWNED, passable, NON-settlement hex. Costs are 5-resource; yields are FLAT (see AggregateRealm).

    /// <summary>Drill into an owned non-settlement hex to manage its 7 plots (R3 entry point).</summary>
    public void ManagePlots(HexTile hex)
    {
        if (!GameplayEnabled || hex == null) return;
        if (!hex.PlotsAvailable) return;
        var ctrl = HexManageController.Instance;
        if (ctrl == null)
        {
            var go = new GameObject("HexManageController");
            ctrl = go.AddComponent<HexManageController>();   // Instance is set inside Enter()
        }
        ctrl.Enter(hex);
    }

    /// <summary>5-resource affordability for a structure level (parallel to CanAffordBuilding).</summary>
    bool CanAffordStructure(StructureLevelDef d) =>
        Food >= d.CostFood && Wood >= d.CostWood && Stone >= d.CostStone
        && Gold >= d.CostGold && Mana >= d.CostMana;

    /// <summary>Spends a structure level's 5-resource cost (parallel to SpendBuilding).</summary>
    void SpendStructure(StructureLevelDef d)
    {
        Food -= d.CostFood; Wood -= d.CostWood; Stone -= d.CostStone;
        Gold -= d.CostGold; Mana -= d.CostMana;
        OnResourcesChanged?.Invoke(Food, Wood, Stone, Gold, Mana);
    }

    public bool CanBuildStructure(HexTile hex, int slot, StructureKind kind)
    {
        if (!GameplayEnabled || hex == null) return false;
        if (!hex.PlotsAvailable) return false;
        if (slot < 0 || slot >= HexTile.SLOT_COUNT) return false;
        if (hex.GetSlot(slot) != null) return false;                         // plot already taken
        if (kind == StructureKind.None) return false;
        if (!StructureCatalog.BuildableOn(kind, hex.Biome, hex.IsMountain)) return false;  // biome gate
        if (AtBuildLimit) return false;   // R5 — realm-wide concurrent-build limiter (R3 plots keep all 7)
        return CanAffordStructure(StructureCatalog.Get(kind, 1));
    }

    public void StartStructure(HexTile hex, int slot, StructureKind kind)
    {
        if (!CanBuildStructure(hex, slot, kind)) return;
        var d = StructureCatalog.Get(kind, 1);
        SpendStructure(d);
        float secs = ScaledBuildSeconds(d.BuildSeconds);   // R5 — Efficiency cut
        var s = new SmallHexStructure
        {
            Kind = kind, Level = 1, State = SlotState.UnderConstruction, TimeRemaining = secs,
            BuildDuration = secs, IsUpgrading = false,   // R3
        };
        hex.SetSlot(slot, s);
        OnStructuresChanged?.Invoke(hex);
        StartCoroutine(StructureConstructionCoroutine(hex, s, 1));
    }

    public bool CanUpgradeStructure(HexTile hex, int slot)
    {
        if (!GameplayEnabled || hex == null || !hex.PlotsAvailable) return false;
        if (slot < 0 || slot >= HexTile.SLOT_COUNT) return false;
        var s = hex.GetSlot(slot);
        if (s == null || s.State != SlotState.Built) return false;
        int next = s.Level + 1;
        if (next > StructureCatalog.MaxLevel(s.Kind)) return false;
        if (AtBuildLimit) return false;   // R5 — concurrent-build limiter
        return CanAffordStructure(StructureCatalog.Get(s.Kind, next));
    }

    public void StartUpgradeStructure(HexTile hex, int slot)
    {
        if (!CanUpgradeStructure(hex, slot)) return;
        var s    = hex.GetSlot(slot);
        int next = s.Level + 1;
        var d    = StructureCatalog.Get(s.Kind, next);
        SpendStructure(d);
        float secs = ScaledBuildSeconds(d.BuildSeconds);   // R5 — Efficiency cut
        s.State         = SlotState.UnderConstruction;
        s.TimeRemaining = secs;
        s.BuildDuration = secs;   // R3 — progress-bar denominator
        s.IsUpgrading   = true;             // R3 — cancel reverts (does NOT clear) an upgrade
        OnStructuresChanged?.Invoke(hex);
        StartCoroutine(StructureConstructionCoroutine(hex, s, next));
    }

    IEnumerator StructureConstructionCoroutine(HexTile hex, SmallHexStructure s, int targetLevel)
    {
        _activeBuilds++;   // R5 — occupies a concurrent-build slot until it completes / cancels
        try
        {
            // Guard ownership + non-settlement mid-build: losing the hex (ClearSlots) or a settlement
            // founded on it must cancel the in-flight structure rather than completing on a dead plot.
            while (s.State == SlotState.UnderConstruction && s.TimeRemaining > 0f
                   && hex.PlotsAvailable)
            {
                s.TimeRemaining -= Time.deltaTime;
                yield return null;
            }
            // Re-fetch ownership: if the hex changed hands its _slots were nulled, so this object is orphaned.
            if (s.State != SlotState.UnderConstruction || !hex.PlotsAvailable)
                yield break;   // cancelled (ownership lost / settlement founded mid-build)
            bool housingChanged = StructureCatalog.Get(s.Kind, targetLevel).HousingBonus > 0;
            s.State       = SlotState.Built;
            s.Level       = targetLevel;
            s.IsUpgrading = false;   // R3
            if (housingChanged) _sim.Recompute(CapitalFounded, CastleTile);   // Village housing raises PopCap immediately
            OnStructuresChanged?.Invoke(hex);
        }
        finally { _activeBuilds = Mathf.Max(0, _activeBuilds - 1); }
    }

    /// <summary>R3 — cancel an in-flight build/upgrade (only while UnderConstruction). 50% refund
    /// (rounded down) of the level currently being built. An initial build CLEARS the plot; an
    /// upgrade REVERTS to the previously-built level (does not destroy the structure).</summary>
    public void CancelStructure(HexTile hex, int slot)
    {
        if (hex == null || slot < 0 || slot >= HexTile.SLOT_COUNT) return;
        var s = hex.GetSlot(slot);
        if (s == null || s.State != SlotState.UnderConstruction) return;

        // Refund 50% of the cost that was paid for THIS in-flight step.
        int refundLevel = s.IsUpgrading ? s.Level + 1 : s.Level;
        var d = StructureCatalog.Get(s.Kind, refundLevel);
        Food  += d.CostFood  / 2;
        Wood  += d.CostWood  / 2;
        Stone += d.CostStone / 2;
        Gold  += d.CostGold  / 2;
        Mana  += d.CostMana  / 2;

        if (s.IsUpgrading)
        {
            s.State       = SlotState.Built;   // revert to the existing built level
            s.IsUpgrading = false;
        }
        else
        {
            s.State = SlotState.Built;         // R5 — flip off UnderConstruction so the orphaned coroutine
            hex.SetSlot(slot, null);           // exits its loop now and frees the concurrent-build slot
        }

        OnResourcesChanged?.Invoke(Food, Wood, Stone, Gold, Mana);
        OnStructuresChanged?.Invoke(hex);
    }

    // ════════════════════════════════════════════════════════════════════════════
    // R5 — RESEARCH LAYER (University → tech tree). All in-memory (no save); INERT until a node fires.
    // ════════════════════════════════════════════════════════════════════════════

    readonly ResearchState _research = new ResearchState();
    /// <summary>Live research progress (researched set + in-flight projects). Read by the tech-tree UI.</summary>
    public ResearchState Research => _research;

    // ── R5 Stage 2 (Development) — research-gated buildings + the market exchange charter (in-memory). ──
    // Buildings that only become buildable once their unlock node is researched. Everything NOT in this
    // gated set is unlocked by default (so existing buildings stay available). INERT until a node fires.
    readonly HashSet<BuildingKind> _unlockedBuildings = new HashSet<BuildingKind>();
    static readonly BuildingKind[] s_gatedBuildings = { BuildingKind.MagicTower, BuildingKind.Embassy };
    bool _marketCharter;   // dev_market researched → the on-map resource exchange is available.

    /// <summary>True if this building kind may be built (default-unlocked unless it is a research-gated kind
    /// whose unlock node hasn't been researched yet). Drives CanBuildBuilding + the UI build list.</summary>
    public bool IsBuildingUnlocked(BuildingKind kind)
    {
        for (int i = 0; i < s_gatedBuildings.Length; i++)
            if (s_gatedBuildings[i] == kind) return _unlockedBuildings.Contains(kind);
        return true;   // everything else is available from the start
    }

    /// <summary>Highest researched road tier (0..5). Drives the army move bonus + road gold income.</summary>
    public int RoadTier => _research.RoadTier;
    /// <summary>Realm-wide army map move-speed multiplier from roads (1.0 = no roads; +6% per tier).</summary>
    public float RoadMoveMult => 1f + 0.06f * _research.RoadTier;
    /// <summary>Flat gold/tick a given road tier adds to the realm economy (escalating, matches catalog tags).</summary>
    public static int RoadGoldFor(int tier)
    {
        switch (Mathf.Clamp(tier, 0, 5))
        {
            case 1:  return 2;
            case 2:  return 4;
            case 3:  return 7;
            case 4:  return 11;
            case 5:  return 16;
            default: return 0;
        }
    }
    /// <summary>True once the Trade Charter (dev_market) is researched → the on-map exchange is usable.</summary>
    public bool MarketUnlocked => _marketCharter;

    // ── On-map resource exchange (unlocked by dev_market) ──────────────────────────
    // Resource indices match RealmSim / ResearchCatalog: 0 Food, 1 Wood, 2 Stone, 3 Gold, 4 Mana, 5 Metal.
    // Rate: give EXCHANGE_RATE of the source per 1 of the target (2:1 — ⟨calibrate⟩). The exchange can
    // NEVER create resources from nothing or drive a stockpile negative (validated in CanExchange).
    public const int EXCHANGE_RATE = 2;

    int GetResource(int idx)
    {
        switch (idx)
        {
            case 0: return Food;  case 1: return Wood;  case 2: return Stone;
            case 3: return Gold;  case 4: return Mana;  case 5: return Metal;
            default: return 0;
        }
    }
    void AddResource(int idx, int delta)
    {
        switch (idx)
        {
            case 0: Food  = Mathf.Max(0, Food  + delta); break;
            case 1: Wood  = Mathf.Max(0, Wood  + delta); break;
            case 2: Stone = Mathf.Max(0, Stone + delta); break;
            case 3: Gold  = Mathf.Max(0, Gold  + delta); break;
            case 4: Mana  = Mathf.Max(0, Mana  + delta); break;
            case 5: Metal = Mathf.Max(0, Metal + delta); break;
        }
    }

    /// <summary>Current stockpile of resource <paramref name="idx"/> (0 Food … 5 Metal) — for the exchange UI.</summary>
    public int GetResourceAmount(int idx) => GetResource(idx);

    /// <summary>Largest sensible amount of resource <paramref name="idx"/> to spend in one exchange — its
    /// stockpile floored to a whole multiple of the rate, so "Max" never burns a no-yield remainder.</summary>
    public int ExchangeMaxSpend(int idx) => Mathf.Max(0, GetResource(idx) / EXCHANGE_RATE * EXCHANGE_RATE);

    /// <summary>How much of <paramref name="toIdx"/> the player would receive for spending
    /// <paramref name="fromAmount"/> of <paramref name="fromIdx"/> (floored; 0 if the trade is invalid).</summary>
    public int ExchangeYield(int fromIdx, int toIdx, int fromAmount)
    {
        if (!_marketCharter) return 0;
        if (fromIdx < 0 || fromIdx > 5 || toIdx < 0 || toIdx > 5 || fromIdx == toIdx) return 0;
        if (fromAmount <= 0) return 0;
        return fromAmount / EXCHANGE_RATE;   // floor; needs ≥ EXCHANGE_RATE to yield anything
    }

    /// <summary>Can the player exchange <paramref name="fromAmount"/> of one resource for another right now?</summary>
    public bool CanExchange(int fromIdx, int toIdx, int fromAmount)
    {
        if (!GameplayEnabled) return false;
        int yield = ExchangeYield(fromIdx, toIdx, fromAmount);
        if (yield <= 0) return false;                       // invalid pair / nothing produced
        return GetResource(fromIdx) >= fromAmount;          // can't overspend / go negative
    }

    /// <summary>Spend <paramref name="fromAmount"/> of one resource for the floored 2:1 yield of another.
    /// No-ops (and creates nothing) unless CanExchange passes.</summary>
    public void DoExchange(int fromIdx, int toIdx, int fromAmount)
    {
        if (!CanExchange(fromIdx, toIdx, fromAmount)) return;
        int yield = ExchangeYield(fromIdx, toIdx, fromAmount);
        AddResource(fromIdx, -fromAmount);   // spend (clamped ≥0; CanExchange already guaranteed enough)
        AddResource(toIdx,   +yield);        // grant the floored yield
        OnResourcesChanged?.Invoke(Food, Wood, Stone, Gold, Mana);
    }

    // ── Concurrent-build limiter (USER DECISION a) — a realm-wide cap on how many buildings/structures
    // may be UNDER CONSTRUCTION at once. Starts 1; the Economy "builder-slot" nodes raise it 1→2→3.
    // HexTile.BuildingSlotCap STAYS int.MaxValue — this is a concurrency limit, not a per-hex count cap. ──
    int _buildLimit = 1;
    int _activeBuilds;
    /// <summary>Max concurrent constructions (1..3), raised by Economy builder-slot research.</summary>
    public int BuildLimit => Mathf.Clamp(_buildLimit, 1, 3);
    /// <summary>How many buildings/structures are currently under construction across the realm.</summary>
    public int ActiveBuilds => _activeBuilds;
    /// <summary>True when no further construction may START until one finishes.</summary>
    public bool AtBuildLimit => _activeBuilds >= BuildLimit;

    /// <summary>University level on the CAPITAL tile (0 if not built / capital lost). Gates research depth.</summary>
    public int UniversityLevel
    {
        get
        {
            if (CastleTile == null || !CastleTile.IsOwned || CastleTile.SettleState != SlotState.Built)
                return 0;   // capital lost/abandoned → research depth collapses (guarded everywhere)
            var u = CastleTile.GetBuilding(BuildingKind.University);
            return (u != null && u.State == SlotState.Built) ? u.Level : 0;
        }
    }

    /// <summary>True once a University is built on the capital (research entry point exists).</summary>
    public bool HasUniversity => UniversityLevel > 0;

    /// <summary>True if a University building is present on a held capital in ANY state (Built OR
    /// UnderConstruction). Used to guard research cancellation so UPGRADING the University — which
    /// flips it to UnderConstruction and momentarily drops UniversityLevel to 0 — does NOT wipe
    /// in-flight research. Only a truly lost/abandoned capital (no University at all) cancels research.</summary>
    public bool UniversityExists
    {
        get
        {
            if (CastleTile == null || !CastleTile.IsOwned || CastleTile.SettleState != SlotState.Built)
                return false;
            return CastleTile.GetBuilding(BuildingKind.University) != null;
        }
    }

    // ── Research-time scaling: empire-tax (anti-snowball) × library speed-up × efficiency ──
    /// <summary>Owned BUILT settlements (drives the empire-size research tax).</summary>
    public int OwnedSettlementCount
    {
        get
        {
            int n = 0;
            foreach (var m in ((IRealmQuery)this).OwnedTiles())
                if (m.SettleState == SlotState.Built && m.HasSettlement) n++;
            return n;
        }
    }

    /// <summary>Count of BUILT buildings of a kind across all owned built settlements.</summary>
    public int CountBuildings(BuildingKind kind)
    {
        int n = 0;
        foreach (var m in ((IRealmQuery)this).OwnedTiles())
        {
            if (m.SettleState != SlotState.Built || m.BuildingCount == 0) continue;
            foreach (var b in m.Buildings)
                if (b.Kind == kind && b.State == SlotState.Built) n++;
        }
        return n;
    }

    // Empire tax (USER DECISION c, GENTLE): ×(1 + 0.05×(ownedSettlements−1)), clamped [1,2].
    float EmpireTax => Mathf.Clamp(1f + 0.05f * (OwnedSettlementCount - 1), 1f, 2f);
    // Each Library cuts research time −15% (floor −60%).
    float LibraryMult => Mathf.Clamp(1f - 0.15f * CountBuildings(BuildingKind.Library), 0.40f, 1f);
    // Efficiency research nodes cut research time (clamped, stacks).
    float EfficiencyMult => Mathf.Clamp(1f - _research.EfficiencyPct, 0.40f, 1f);

    /// <summary>Build/upgrade time multiplier from researched Efficiency nodes (1.0 until researched).</summary>
    public float BuildTimeMult => Mathf.Clamp(1f - _research.EfficiencyPct, 0.40f, 1f);
    /// <summary>Scales a base build/upgrade duration by the Efficiency cut (floor 0.5s).</summary>
    public float ScaledBuildSeconds(float baseSecs) => Mathf.Max(0.5f, baseSecs * BuildTimeMult);

    int   ScaledGold(ResearchNodeDef n) => Mathf.CeilToInt(n.CostGold * EmpireTax);
    int   ScaledMana(ResearchNodeDef n) => Mathf.CeilToInt(n.CostMana * EmpireTax);
    float EffectiveSecs(ResearchNodeDef n) =>
        Mathf.Max(0.5f, ResearchCatalog.BASE_SECS * EmpireTax * LibraryMult * EfficiencyMult);

    /// <summary>Scaled Gold/Mana cost a node currently costs (after empire-tax) — for UI affordability.</summary>
    public void ResearchCost(string id, out int gold, out int mana)
    {
        var n = ResearchCatalog.Get(id);
        gold = ScaledGold(n); mana = ScaledMana(n);
    }

    /// <summary>Why a node can't be researched right now ("" = it CAN). For the tech-tree UI.</summary>
    public string ResearchBlockedReason(string id)
    {
        var n = ResearchCatalog.Get(id);
        if (n.Id == null) return "unknown";
        if (_research.IsDone(id))                            return "researched";
        if (_research.IsActive(id))                          return "in progress";
        if (_research.InProgress.Count >= _research.ResearchSlots) return "No free slot";
        if (UniversityLevel < n.UniLevelReq)                return $"Requires University L{n.UniLevelReq}";
        if (n.PrereqId != "" && !_research.IsDone(n.PrereqId))
            return $"Requires {ResearchCatalog.Get(n.PrereqId).DisplayName}";
        int g = ScaledGold(n), m = ScaledMana(n);
        if (Gold < g || Mana < m)
        {
            var parts = new List<string>();
            if (Gold < g) parts.Add($"{g}G");
            if (Mana < m) parts.Add($"{m}M");
            return "Need " + string.Join(" ", parts);
        }
        return "";
    }

    /// <summary>Can the player START this node right now?</summary>
    public bool CanResearch(string id) => ResearchBlockedReason(id) == "";

    /// <summary>Pay the (taxed) cost and queue a node into a free research slot.</summary>
    public void StartResearch(string id)
    {
        if (!CanResearch(id)) return;
        var n = ResearchCatalog.Get(id);
        Gold -= ScaledGold(n); Mana -= ScaledMana(n);
        OnResourcesChanged?.Invoke(Food, Wood, Stone, Gold, Mana);
        float secs = EffectiveSecs(n);
        _research.InProgress.Add(new ResearchState.Active { Id = id, Total = secs, Remaining = secs });
        OnResearchChanged?.Invoke();
    }

    /// <summary>Apply a finished node's tagged effect — the single dispatch spine for every system.</summary>
    void CompleteResearch(string id)
    {
        var n = ResearchCatalog.Get(id);
        if (n.Id == null) return;
        _research.Done.Add(id);
        switch (n.Effect)
        {
            case ResearchEffect.ArmySlots:                            // Military → army tokens
                SetArmySlots(n.Payload);
                break;
            case ResearchEffect.ProdPercent:                         // Economy → per-resource production %
                if (n.Payload >= 0 && n.Payload < _sim.ProdMult.Length)
                    _sim.ProdMult[n.Payload] += n.EffectPct;
                break;
            case ResearchEffect.BuilderSlot:                         // Economy → concurrent-build limiter
                _buildLimit = Mathf.Clamp(Mathf.Max(_buildLimit, n.Payload), 1, 3);
                break;
            case ResearchEffect.ResearchSlot:                        // Development → 2nd research slot
                _research.ResearchSlots = Mathf.Max(_research.ResearchSlots, 2);
                break;
            case ResearchEffect.Efficiency:                          // Development → −build/research time
                _research.EfficiencyPct += n.EffectPct;
                break;
            case ResearchEffect.Roads:                               // Development → army move + road gold
                _research.RoadTier = Mathf.Clamp(Mathf.Max(_research.RoadTier, n.Payload), 0, 5);
                _sim.RoadGoldBonus = RoadGoldFor(_research.RoadTier);
                break;
            case ResearchEffect.UnlockBuilding:                      // Development → make a building buildable
                _unlockedBuildings.Add((BuildingKind)n.Payload);
                break;
            case ResearchEffect.MarketCharter:                       // Development → on-map resource exchange
                _marketCharter = true;
                break;
        }
        OnResearchChanged?.Invoke();
    }

    // Per-frame research timer (decoupled from the 5s economy cadence, like the build coroutines).
    // The countdown UI refresh is throttled (~4 Hz) so the tech-tree panel isn't torn down every frame.
    IEnumerator ResearchCoroutine()
    {
        float uiAccum = 0f;
        while (true)
        {
            yield return null;
            if (!GameplayEnabled) continue;

            // Guard the University single-point-of-failure: if the capital (and thus the University) is
            // lost/abandoned, cancel any in-flight research rather than completing it on a dead host.
            // Key off University EXISTENCE (any state), NOT its level — else upgrading the University
            // (briefly UnderConstruction → level 0) would wrongly wipe + forfeit in-flight research.
            if (!UniversityExists)
            {
                if (_research.InProgress.Count > 0)
                {
                    _research.InProgress.Clear();
                    OnResearchChanged?.Invoke();
                }
                continue;
            }
            if (_research.InProgress.Count == 0) continue;

            bool completed = false;
            for (int i = _research.InProgress.Count - 1; i >= 0; i--)
            {
                var a = _research.InProgress[i];
                a.Remaining -= Time.deltaTime;
                if (a.Remaining <= 0f)
                {
                    _research.InProgress.RemoveAt(i);
                    CompleteResearch(a.Id);
                    completed = true;
                }
            }
            uiAccum += Time.deltaTime;
            if (completed || uiAccum >= 0.25f)   // throttle countdown refreshes (~4 Hz)
            {
                uiAccum = 0f;
                OnResearchChanged?.Invoke();   // drives the countdown bar (+ effect refresh on completion)
            }
            if (completed) _sim.Recompute(CapitalFounded, CastleTile);
        }
    }

    // ── Action: Move Army ─────────────────────────────────────────────────────

    public void MoveArmy(HexTile destination)
    {
        var army = ActiveArmy;
        if (army.IsBusy || !GameplayEnabled || !army.IsAlive) return;
        if (!destination.IsPassable) return;
        if (destination == army.CurrentTile) return;

        if (army.IsCamped) DismantleCamp();   // moving breaks camp
        _mover.SetParkedOnSettlement(army.Index, false);   // leaving un-parks (audit M1)

        army.IsBusy = true;
        var path = HexPathfinder.FindPath(army.CurrentTile, destination, _grid);
        int idx = army.Index;
        _mover.MoveAlongPath(idx, path, () =>
        {
            army.CurrentTile = destination;
            army.IsBusy      = false;
            RefreshParked(idx);
        }, ArmySecsPerHex(army));
    }

    /// <summary>Park or un-park army <paramref name="idx"/> based on whether it sits idle on a settlement.</summary>
    void RefreshParked(int idx)
    {
        var army = _armies[idx];
        if (army == null) return;
        // An army with no men (the two empty armies that spawn at founding, or a wiped army) renders
        // NO map sprite AND no banner — it becomes visible only once units are trained into it.
        bool present = army.IsAlive && army.TotalMen > 0;
        _mover.SetArmyVisible(idx, present);
        _mover.SetParkedOnSettlement(idx, present && !army.IsBusy && IsSettled(army.CurrentTile));
    }

    // ── Army action bar: Move / Camp / Occupy ───────────────────────────────────
    private const float SEC_PER_HEX = 0.45f;
    private bool _moveArmed;

    // R5 — an unplaced army (CurrentTile==null, no token until first muster) can't be moved.
    public void ArmMove() { _moveArmed = !ActiveArmy.IsBusy && ActiveArmy.CurrentTile != null; if (!_moveArmed) ClearMovePath(); }
    public void CancelMoveArm() { _moveArmed = false; ClearMovePath(); }
    public bool IsMoveArmed => _moveArmed;

    private GameObject _movePathGO;
    private static Material s_moveLineMat;

    public void PreviewMovePath(HexTile dest)
    {
        if (!_moveArmed || dest == null || !dest.IsPassable || dest == ActiveArmy.CurrentTile)
            { ClearMovePath(); return; }
        var path = HexPathfinder.FindPath(ActiveArmy.CurrentTile, dest, _grid);
        if (path == null || path.Count < 2) { ClearMovePath(); return; }

        if (_movePathGO == null)
        {
            _movePathGO = new GameObject("MovePath");
            var lr = _movePathGO.AddComponent<LineRenderer>();
            lr.useWorldSpace = true; lr.widthMultiplier = 0.20f; lr.sortingOrder = 8;
            if (s_moveLineMat == null)
            {
                s_moveLineMat = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color"));
                s_moveLineMat.color = new Color(0.30f, 0.85f, 1f, 0.85f);
                s_moveLineMat.renderQueue = 3200;
            }
            lr.sharedMaterial = s_moveLineMat;
        }
        var line = _movePathGO.GetComponent<LineRenderer>();
        line.positionCount = path.Count;
        for (int i = 0; i < path.Count; i++)
            line.SetPosition(i, path[i].transform.position + Vector3.up * 0.30f);
    }

    public void ClearMovePath() { if (_movePathGO != null) { Destroy(_movePathGO); _movePathGO = null; } }

    int EstimateTravelSeconds(HexTile target)
    {
        var path = HexPathfinder.FindPath(ActiveArmy.CurrentTile, target, _grid);
        int steps = path != null ? Mathf.Max(0, path.Count - 1) : 0;
        // R5 — faster regiments (higher ArmyMapSpeed) take less time per hex; pathing unchanged.
        // R5 Stage 2 — realm Roads further speed every army (RoadMoveMult = 1 + 6%·tier; 1.0 until researched).
        float speed = Mathf.Max(0.01f, ActiveArmy != null ? ActiveArmy.ArmyMapSpeed : 1f) * RoadMoveMult;
        return Mathf.Max(1, Mathf.CeilToInt(steps * SEC_PER_HEX / speed));
    }

    /// <summary>R5 — per-hex animation duration for an army, scaled by its slowest regiment's map speed.
    /// R5 Stage 2 — also divided by RoadMoveMult so researched Roads visibly quicken the march.</summary>
    float ArmySecsPerHex(ArmyData army) =>
        _mover.BaseSecsPerHex / (Mathf.Max(0.01f, army != null ? army.ArmyMapSpeed : 1f) * RoadMoveMult);

    public void ConfirmMove(HexTile target)
    {
        _moveArmed = false;
        ClearMovePath();
        MoveArmy(target);
    }

    public void StartCamp()
    {
        var army = ActiveArmy;
        if (army.IsBusy || army.IsCamped || !GameplayEnabled || !army.IsAlive) return;
        army.IsBusy = true;
        StartCoroutine(CampCoroutine(army));
    }

    IEnumerator CampCoroutine(ArmyData army)
    {
        int idx = army.Index;
        float t = 5f;
        while (t > 0f)
        {
            _mover.ShowAboveText(idx, $"Making camp: {Mathf.CeilToInt(t)}");
            t -= Time.deltaTime;
            yield return null;
        }
        _mover.HideAboveText(idx);
        army.IsCamped = true;
        army.CampTile = army.CurrentTile;
        army.CampTile.ShowCamp(0);
        army.IsBusy = false;
        OnArmyCampChanged?.Invoke(idx, true);
    }

    public void DismantleCamp()
    {
        var army = ActiveArmy;
        if (!army.IsCamped) return;
        if (army.CampTile != null) army.CampTile.HideCamp();
        army.IsCamped = false;
        army.CampTile = null;
        OnArmyCampChanged?.Invoke(army.Index, false);
    }

    public bool CanOccupyCurrent()
    {
        var army = ActiveArmy;
        if (army == null || army.CurrentTile == null) return false;
        var grp = army.CurrentTile.Group;
        if (grp != null && grp.Garrison != null && grp.Garrison.Exists(u => u.IsAlive))
            return false;
        return true;
    }

    public void StartOccupyCurrent()
    {
        var army = ActiveArmy;
        if (army.IsBusy || !GameplayEnabled || !army.IsAlive) return;
        if (!CanOccupyCurrent()) return;
        if (army.IsCamped) DismantleCamp();
        _mover.SetParkedOnSettlement(army.Index, false);
        army.IsBusy = true;
        StartCoroutine(OccupyCurrentCoroutine(army));
    }

    IEnumerator OccupyCurrentCoroutine(ArmyData army)
    {
        int idx = army.Index;
        float t = 5f;
        while (t > 0f)
        {
            _mover.ShowAboveText(idx, $"Occupying: {Mathf.CeilToInt(t)}");
            t -= Time.deltaTime;
            yield return null;
        }
        _mover.HideAboveText(idx);
        var tile = army.CurrentTile;
        if (tile.Group != null) tile.Group.SetOwned(true);
        else                    tile.SetOwned(true);
        _grid.RefreshOwnershipBorder();
        OnTerritoryOccupied?.Invoke(tile);
        army.IsBusy = false;
        RefreshParked(idx);
    }

    // ── Action: Battle + Conquer Territory ───────────────────────────────────

    public void BattleTerritory(TerritoryGroup group)
    {
        var army = ActiveArmy;
        if (army == null || army.IsBusy || !GameplayEnabled) return;
        if (!group.HasBeast) return;
        if (!army.IsAlive) return;
        if (!IsGroupAdjacentToOwnedTerritory(group)) return;

        if (army.IsCamped) DismantleCamp();
        _mover.SetParkedOnSettlement(army.Index, false);
        army.IsBusy = true;
        int idx     = army.Index;
        var dest    = group.GetRepresentativeTile();
        var path    = HexPathfinder.FindPath(army.CurrentTile, dest, _grid);
        _mover.MoveAlongPath(idx, path, () =>
        {
            army.CurrentTile = dest;
            LaunchBattle(army, group);
        }, ArmySecsPerHex(army));
    }

    void LaunchBattle(ArmyData army, TerritoryGroup group)
    {
        BattleContext.Reset();
        BattleContext.AttackerArmyIndex = army.Index;
        BattleContext.AttackerUnits     = army.Units;
        BattleContext.DefenderUnits     = group.Garrison;
        // R5 — build the ≤10 ephemeral sprite allocation per side (men re-spread across clone sprites).
        // AttackerUnits/DefenderUnits stay the write-back source-of-truth; these are what we SPAWN.
        BattleContext.AttackerSprites   = BuildBattleSprites(army.Units);
        BattleContext.DefenderSprites   = BuildBattleSprites(group.Garrison);
        BattleContext.TargetGroup       = group;

        ComputeBattleBorder(group);

        var atkGroup = army.CurrentTile?.Group;
        if (atkGroup != null && atkGroup.IsOwned)
        {
            BattleContext.AttackerAllHexes = new List<HexTile>(atkGroup.Members);
        }
        else
        {
            Vector3 defC = Vector3.zero;
            foreach (var m in group.Members) { var p = m.transform.position; p.y = 0f; defC += p; }
            defC /= group.Members.Count;
            TerritoryGroup nearest = null; float best = float.MaxValue;
            foreach (var g in _grid.AllGroups())
            {
                if (!g.IsOwned) continue;
                Vector3 ac = Vector3.zero;
                foreach (var m in g.Members) { var p = m.transform.position; p.y = 0f; ac += p; }
                ac /= g.Members.Count;
                float d = Vector3.Distance(ac, defC);
                if (d < best) { best = d; nearest = g; }
            }
            BattleContext.AttackerAllHexes = nearest != null
                ? new List<HexTile>(nearest.Members)
                : new List<HexTile>();
        }

        // Settlement/Walls fortifications protect the DEFENDED territory, so the
        // defence bonus is computed over the defender's hexes and applied to the
        // DEFENDER. The attacker carries no fortification bonus in P1.
        ComputeMilitaryBonuses(BattleContext.DefenderAllHexes, out var dAtk, out var dDef);
        BattleContext.DefenderAttackMult  = dAtk;   // 1f — settlements give no attack bonus
        BattleContext.DefenderDefenceMult = dDef;
        BattleContext.AttackerAttackMult  = 1f;
        BattleContext.AttackerDefenceMult = 1f;
        BattleContext.AttackerHasVision   = false;   // no vision/tower system in P1

        var bmGO = new GameObject("BattleManager");
        DontDestroyOnLoad(bmGO);
        var bm   = bmGO.AddComponent<BattleManager>();
        bm.Begin(
            won      => OnBattleComplete(army, group, won),
            onRetreat: () => OnBattleRetreat(army));
    }

    // ── R5 — battle sprite allocation (≤10 dynamic-capacity sprites/side) ───────────────────────
    // Base ~50 men per sprite; if a side needs >10 sprites we cap at 10 and re-spread its men across
    // 10 slots proportional to per-type men (largest-remainder), so capacity scales up. Every battle
    // invariant is preserved: Men immutable mid-battle, men→HP pool (MaxHP=Men×PerManHP),
    // LiveMen=ceil(HP/PerManHP) attrition, garrison hpMult (PerManHP copied), RPS CounterMult.
    const int BATTLE_C0          = 50;   // men per sprite at base capacity
    const int BATTLE_MAX_SPRITES = 10;   // hard cap on sprites per side

    /// <summary>R5 — allocate a side's living regiments into ≤10 ephemeral battlefield sprites.</summary>
    List<UnitData> BuildBattleSprites(List<UnitData> regiments)
    {
        var sprites = new List<UnitData>();
        if (regiments == null) return sprites;

        int nTypes = System.Enum.GetValues(typeof(UnitData.UnitType)).Length;
        var typeMen   = new int[nTypes];
        var typeProto = new UnitData[nTypes];
        foreach (var r in regiments)
        {
            if (r == null || !r.IsAlive || r.Men <= 0) continue;
            int t = (int)r.Type;
            typeMen[t] += r.Men;
            if (typeProto[t] == null) typeProto[t] = r;
        }

        // Active types + desired sprite counts (ceil men/C0). Skip types with 0 men.
        var active  = new List<int>();
        var desired = new int[nTypes];
        int totalMen = 0, totalDesired = 0;
        for (int t = 0; t < nTypes; t++)
        {
            if (typeMen[t] <= 0) continue;
            active.Add(t);
            desired[t]    = Mathf.Max(1, Mathf.CeilToInt(typeMen[t] / (float)BATTLE_C0));
            totalMen     += typeMen[t];
            totalDesired += desired[t];
        }
        if (active.Count == 0) return sprites;

        var slots = new int[nTypes];
        if (totalDesired <= BATTLE_MAX_SPRITES)
        {
            foreach (int t in active) slots[t] = desired[t];
        }
        else
        {
            // Largest-remainder apportionment of 10 slots over per-type men.
            var frac = new float[nTypes];
            int assigned = 0;
            foreach (int t in active)
            {
                float raw = typeMen[t] / (float)totalMen * BATTLE_MAX_SPRITES;
                int   fl  = Mathf.Clamp(Mathf.FloorToInt(raw), 1, typeMen[t]); // ≥1, never more than men
                slots[t]  = fl;
                frac[t]   = raw - Mathf.FloorToInt(raw);
                assigned += fl;
            }
            int diff = BATTLE_MAX_SPRITES - assigned;
            // Hand out remaining slots to the largest fractions (where slots[t] < typeMen[t]).
            while (diff > 0)
            {
                int bestT = -1; float bestF = -1f;
                foreach (int t in active)
                    if (slots[t] < typeMen[t] && frac[t] > bestF) { bestF = frac[t]; bestT = t; }
                if (bestT < 0) break;   // all types maxed at their men count
                slots[bestT]++; frac[bestT] = -1f; diff--;
            }
            // Over-assigned (floors summed >10 due to the ≥1 clamps): trim from largest slots>1.
            while (diff < 0)
            {
                int bestT = -1, bestS = 1;
                foreach (int t in active)
                    if (slots[t] > bestS) { bestS = slots[t]; bestT = t; }
                if (bestT < 0) break;
                slots[bestT]--; diff++;
            }
        }

        // Materialise each type's men evenly across its slots (largest-remainder on men too).
        foreach (int t in active)
        {
            int n = slots[t];
            if (n <= 0) continue;
            int baseMen = typeMen[t] / n;
            int extra   = typeMen[t] % n;
            for (int i = 0; i < n; i++)
            {
                int menI = baseMen + (i < extra ? 1 : 0);
                if (menI <= 0) continue;
                sprites.Add(CloneRegiment(typeProto[t], menI));
            }
        }
        return sprites;
    }

    /// <summary>R5 — fresh ephemeral sprite of <paramref name="men"/> men of the proto's type. Copies
    /// PerManHP so garrison hpMult (e.g. 1.3×) is preserved; HP pool = Men × PerManHP at full health.</summary>
    static UnitData CloneRegiment(UnitData proto, int men)
    {
        var u = new UnitData(proto.Type, 1f, men);
        u.PerManHP  = proto.PerManHP;          // preserve any hpMult baked into the source regiment
        u.MaxHP     = men * u.PerManHP;
        u.CurrentHP = u.MaxHP;
        return u;
    }

    /// <summary>R5 — fold battlefield casualties back into the stored regiments PER TYPE. Survivors of
    /// a type = Σ ceil(sprite.CurrentHP / PerManHP) over that type's sprites; written onto that type's
    /// source regiment (Men/MaxHP/CurrentHP at full health). Dead regiments fall to 0 and are pruned.
    /// Multiple source regiments of one type are collapsed onto the first (the proto used for sprites).</summary>
    static void ReconcileSurvivors(List<UnitData> source, List<UnitData> sprites)
    {
        if (source == null) return;
        int nTypes = System.Enum.GetValues(typeof(UnitData.UnitType)).Length;
        var surv = new int[nTypes];
        if (sprites != null)
            foreach (var s in sprites)
            {
                if (s == null || s.PerManHP <= 0f) continue;
                surv[(int)s.Type] += Mathf.Max(0, Mathf.CeilToInt(s.CurrentHP / s.PerManHP));
            }

        // Assign survivors onto the FIRST living regiment of each type (the proto); zero the rest.
        var assigned = new bool[nTypes];
        foreach (var r in source)
        {
            if (r == null) continue;
            int t = (int)r.Type;
            int men;
            if (!assigned[t]) { men = surv[t]; assigned[t] = true; }
            else              { men = 0; }    // collapse extra same-type regiments onto the proto
            r.Men       = men;
            r.MaxHP     = men * r.PerManHP;
            r.CurrentHP = r.MaxHP;
        }
        source.RemoveAll(u => u == null || !u.IsAlive);
    }

    void ComputeBattleBorder(TerritoryGroup targetGroup)
    {
        var ownedSet = new HashSet<HexTile>();
        foreach (var g in _grid.AllGroups())
            if (g.IsOwned)
                foreach (var m in g.Members)
                    ownedSet.Add(m);

        var atkBorder = new List<HexTile>();
        var defBorder = new List<HexTile>();
        var atkSet    = new HashSet<HexTile>();
        var defSet    = new HashSet<HexTile>();

        foreach (var defHex in targetGroup.Members)
        {
            bool touchesOwned = false;
            foreach (var nb in defHex.Neighbors)
            {
                if (!ownedSet.Contains(nb)) continue;
                touchesOwned = true;
                if (atkSet.Add(nb)) atkBorder.Add(nb);
            }
            if (touchesOwned && defSet.Add(defHex)) defBorder.Add(defHex);
        }

        if (atkBorder.Count == 0)
        {
            var rep = CastleTile ?? targetGroup.GetRepresentativeTile();
            if (rep != null) atkBorder.Add(rep);
        }
        if (defBorder.Count == 0)
        {
            int n = Mathf.Min(3, targetGroup.Members.Count);
            for (int i = 0; i < n; i++) defBorder.Add(targetGroup.Members[i]);
        }

        BattleContext.AttackerBorderHexes = atkBorder;
        BattleContext.DefenderBorderHexes = defBorder;
        BattleContext.DefenderAllHexes    = new List<HexTile>(targetGroup.Members);

        Vector3 atkC = Vector3.zero, defC = Vector3.zero;
        foreach (var h in atkBorder) atkC += h.transform.position;
        foreach (var h in defBorder) defC += h.transform.position;
        atkC /= atkBorder.Count;
        defC /= defBorder.Count;

        Vector3 dir = defC - atkC;
        dir.y = 0f;
        BattleContext.AttackDirection = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.forward;
    }

    void OnBattleRetreat(ArmyData army)
    {
        army.IsBusy    = false;
        GameplayEnabled = true;
    }

    void OnBattleComplete(ArmyData army, TerritoryGroup group, bool won)
    {
        // R5 — battle kept Men immutable and tracked attrition via the ephemeral SPRITES' CurrentHP.
        // Fold the attacker's casualties back per-type from its sprite allocation.
        ReconcileSurvivors(army.Units, BattleContext.AttackerSprites);
        OnArmiesChanged?.Invoke();   // R4 — roster changed (casualties)

        if (won)
        {
            // R5 (D5 plunder fix) — the garrison is no longer mutated mid-battle (sprites took the
            // damage), so plunder must read MEN KILLED as a delta around the defender reconcile.
            // Snapshot BEFORE, reconcile (which zeroes the wiped garrison), then pay off the delta.
            int originalDefMen = SumMen(group?.Garrison);
            if (group != null) ReconcileSurvivors(group.Garrison, BattleContext.DefenderSprites);
            int killed = Mathf.Max(0, originalDefMen - SumMen(group?.Garrison));
            AwardCombatPayout(army, killed);   // R5 — plunder + captured pop, summed by MEN killed
            group.SetBeastDefeated();
            OnTileSelected?.Invoke(SelectedTile ?? army.CurrentTile);
            StartCoroutine(ConquestCoroutine(army, group));
        }
        else
        {
            // Attack repelled — persist the garrison's attrition so a re-attack faces the survivors.
            if (group != null) ReconcileSurvivors(group.Garrison, BattleContext.DefenderSprites);
            _mover.DespawnArmy(army.Index);
            army.IsBusy = false;
            if (SelectedTile != null) OnTileSelected?.Invoke(SelectedTile);
        }
    }

    /// <summary>Σ Men over a regiment list (null-safe). Counts ALL regiments (mid-battle Men is the
    /// immutable pre-battle headcount; post-reconcile dead ones are pruned to 0/removed).</summary>
    static int SumMen(List<UnitData> units)
    {
        int n = 0;
        if (units != null) foreach (var u in units) if (u != null) n += u.Men;
        return n;
    }

    IEnumerator ConquestCoroutine(ArmyData army, TerritoryGroup group)
    {
        int idx = army.Index;
        float t = 5f;
        while (t > 0f)
        {
            if (_mover.IsArmyAlive(idx))
                _mover.ShowAboveText(idx, $"Conquering: {Mathf.CeilToInt(t)}");
            t -= Time.deltaTime;
            yield return null;
        }
        if (_mover.IsArmyAlive(idx))
            _mover.HideAboveText(idx);

        group.SetOwned(true);
        _grid.RefreshOwnershipBorder();
        OnTerritoryOccupied?.Invoke(army.CurrentTile);
        army.IsBusy = false;
        RefreshParked(idx);
    }

    /// <summary>R4 — on a won battle: plunder scaling with MEN KILLED + a one-time clear bonus, plus
    /// captured population added (clamped to housing) to the nearest owned settlement.
    /// R5 (D5) — <paramref name="killed"/> is the garrison men-killed delta computed by the caller
    /// (garrison is no longer mutated mid-battle, so a !IsAlive sum would read 0).</summary>
    void AwardCombatPayout(ArmyData army, int killed)
    {
        int n = killed;
        if (n <= 0) return;

        Gold += n * 2 + 10;   // ⟨calibrate⟩ retuned down — men-based payout was ~2-4× the old per-unit reward
        Food += n * 1;
        Wood += n * 2;

        // Captured pop = ceil(N/3) → nearest owned settlement, clamped to its free housing.
        int captured = Mathf.CeilToInt(n / 3f);
        if (captured > 0)
        {
            var s = FindNearestOwnedSettlement(army.CurrentTile) ?? CastleTile;
            if (s != null)
            {
                int cap = SettlementHousingCap(s);
                int room = Mathf.Max(0, cap - s.SettlePopulation);
                int add  = Mathf.Min(captured, room);
                if (add > 0) s.SetSettlePopulation(s.SettlePopulation + add);
            }
        }

        OnResourcesChanged?.Invoke(Food, Wood, Stone, Gold, Mana);
        _sim.Recompute(CapitalFounded, CastleTile);
    }

    // ── Action: Occupy Territory (move-then-claim, used by territory popup) ──────

    public void OccupyTerritory(HexTile target)
    {
        var army = ActiveArmy;
        if (army.IsBusy || !GameplayEnabled || !army.IsAlive) return;
        if (!target.IsPassable) return;

        if (army.IsCamped) DismantleCamp();
        _mover.SetParkedOnSettlement(army.Index, false);
        army.IsBusy = true;
        int idx = army.Index;
        var path = HexPathfinder.FindPath(army.CurrentTile, target, _grid);
        _mover.MoveAlongPath(idx, path, () =>
        {
            army.CurrentTile = target;
            StartCoroutine(OccupyCoroutine(army, target));
        }, ArmySecsPerHex(army));
    }

    IEnumerator OccupyCoroutine(ArmyData army, HexTile tile)
    {
        int idx = army.Index;
        float remaining = 5f;
        while (remaining > 0f)
        {
            _mover.ShowAboveText(idx, $"Occupying: {Mathf.CeilToInt(remaining)}");
            remaining -= Time.deltaTime;
            yield return null;
        }
        _mover.HideAboveText(idx);
        tile.SetOwned(true);
        _grid.RefreshOwnershipBorder();
        OnTerritoryOccupied?.Invoke(tile);
        army.IsBusy = false;
        RefreshParked(idx);
    }

    // ── R4: recruitment + disband (army-management menu) ────────────────────────
    // Barracks-gated, 5s raise (mirrors the settlement build / WallCoroutine flow). Costs are the
    // 5-resource recruit table; the Mage's cost is MANA (gives magic a sink). Human units consume
    // population from the chosen settlement's pool; mages consume the MagePop pool.

    /// <summary>5-resource + population cost for raising one unit (R4 tuned table).</summary>
    public struct RecruitCost { public int Food, Wood, Stone, Gold, Mana, Pop; }

    public static RecruitCost CostOf(UnitData.UnitType type)
    {
        // ⟨calibrate⟩ R5 per-MAN recruit costs (these are charged ×Men). The old double-digit values
        // were per-man, so a 100-man regiment cost thousands and the player could afford ~1 unit. Now
        // small single-digit per-man costs let an early player (with the raised Start() seed) field a
        // 100+ man regiment. Mage stays a meaningful MANA sink (8/man) but affordable for a small unit.
        switch (type)
        {
            case UnitData.UnitType.Swordsman: return new RecruitCost { Food = 2, Wood = 2, Pop = 1 };
            case UnitData.UnitType.Spearman:  return new RecruitCost { Food = 1, Wood = 3, Pop = 1 };
            case UnitData.UnitType.Archer:    return new RecruitCost { Food = 1, Wood = 3, Pop = 1 };
            case UnitData.UnitType.Knight:    return new RecruitCost { Food = 3, Wood = 2, Gold = 3, Pop = 1 };
            case UnitData.UnitType.Siege:     return new RecruitCost { Wood = 4, Stone = 4, Gold = 4, Pop = 1 };
            default: /* Mage */               return new RecruitCost { Mana = 8, Pop = 1 };   // Pop = 1 MagePop
        }
    }

    bool CanAffordRecruit(RecruitCost c) =>
        Food >= c.Food && Wood >= c.Wood && Stone >= c.Stone && Gold >= c.Gold && Mana >= c.Mana;

    /// <summary>R5 — spend the per-man cost × <paramref name="men"/> for a recruited chunk.</summary>
    void SpendRecruitMen(RecruitCost c, int men)
    {
        Food  = Mathf.Max(0, Food  - c.Food  * men);
        Wood  = Mathf.Max(0, Wood  - c.Wood  * men);
        Stone = Mathf.Max(0, Stone - c.Stone * men);
        Gold  = Mathf.Max(0, Gold  - c.Gold  * men);
        Mana  = Mathf.Max(0, Mana  - c.Mana  * men);
        OnResourcesChanged?.Invoke(Food, Wood, Stone, Gold, Mana);
    }

    /// <summary>A settlement can train units when it has a BUILT Barracks or Royal Barracks.</summary>
    static bool HasBarracks(HexTile s)
    {
        if (s == null) return false;
        var b = s.GetBuilding(BuildingKind.Barracks);
        if (b != null && b.State == SlotState.Built) return true;
        var rb = s.GetBuilding(BuildingKind.RoyalBarracks);
        return rb != null && rb.State == SlotState.Built;
    }

    // R5 — these now sum MEN (not regiments): mage MEN feed MagePopUsed; human MEN feed
    // TotalPopulation (soldiers count as population, so recruiting stays pop-neutral).
    int LivingMageCount()
    {
        int n = 0;
        for (int i = 0; i < _armies.Length; i++)
        {
            var a = _armies[i]; if (a == null) continue;
            foreach (var u in a.Units) if (u.IsAlive && u.Type == UnitData.UnitType.Mage) n += u.Men;
        }
        return n;
    }

    int LivingHumanCount()
    {
        int n = 0;
        for (int i = 0; i < _armies.Length; i++)
        {
            var a = _armies[i]; if (a == null) continue;
            foreach (var u in a.Units) if (u.IsAlive && u.Type != UnitData.UnitType.Mage) n += u.Men;
        }
        return n;
    }

    /// <summary>R5 — total fielded soldiers (men) across all armies (vs the 8% MobilizableMen cap).</summary>
    public int TotalMenOwned()
    {
        int n = 0;
        for (int i = 0; i < _armies.Length; i++)
            if (_armies[i] != null) n += _armies[i].TotalMen;
        return n;
    }

    // ── R5 regiment helpers ──
    void EnsurePendingArrays()
    {
        _pendingMenByArmy    ??= new int[_armies.Length];
        _pendingNewRegByArmy ??= new int[_armies.Length];
    }

    static UnitData FindLivingRegiment(ArmyData army, UnitData.UnitType type)
    {
        if (army == null) return null;
        foreach (var u in army.Units) if (u.IsAlive && u.Type == type) return u;
        return null;
    }

    /// <summary>Men added per Raise tap — fill-even share of the mobilizable pool over the unlocked
    /// slots (⟨calibrate⟩). With 1 slot a tap fills the whole army; with 5 slots, a fifth each.</summary>
    public int RecruitChunkMen()
    {
        int cap   = MobilizableMen;
        int slots = RegimentSlots;
        return Mathf.Max(1, slots > 0 ? cap / slots : cap);
    }

    /// <summary>How many men of <paramref name="type"/> the treasury can pay for (per-man cost ×N).</summary>
    int AffordableMen(RecruitCost c)
    {
        int m = int.MaxValue;
        if (c.Food  > 0) m = Mathf.Min(m, Food  / c.Food);
        if (c.Wood  > 0) m = Mathf.Min(m, Wood  / c.Wood);
        if (c.Stone > 0) m = Mathf.Min(m, Stone / c.Stone);
        if (c.Gold  > 0) m = Mathf.Min(m, Gold  / c.Gold);
        if (c.Mana  > 0) m = Mathf.Min(m, Mana  / c.Mana);
        return m;
    }

    /// <summary>Total living units across all armies (counted against ArmyCap).</summary>
    public int TotalUnitsOwned()
    {
        int n = 0;
        for (int i = 0; i < _armies.Length; i++)
        {
            var a = _armies[i]; if (a == null) continue;
            foreach (var u in a.Units) if (u.IsAlive) n++;
        }
        return n;
    }

    /// <summary>Owned, built settlements that can train units (have a Barracks/Royal Barracks). UI list.</summary>
    public List<HexTile> RaisePoints()
    {
        var list = new List<HexTile>();
        if (_grid == null) return list;
        foreach (var grp in _grid.AllGroups())
        {
            if (!grp.IsOwned) continue;
            foreach (var m in grp.Members)
                if (m.SettleState == SlotState.Built && HasBarracks(m)) list.Add(m);
        }
        return list;
    }

    HexTile FindNearestOwnedSettlement(HexTile from)
    {
        if (_grid == null) return CastleTile;
        HexTile best = null; float bd = float.MaxValue;
        foreach (var grp in _grid.AllGroups())
        {
            if (!grp.IsOwned) continue;
            foreach (var m in grp.Members)
            {
                if (m.SettleState != SlotState.Built) continue;
                float d = (from != null)
                    ? Vector3.Distance(from.transform.position, m.transform.position) : 0f;
                if (d < bd) { bd = d; best = m; }
            }
        }
        return best;
    }

    /// <summary>Per-settlement housing cap (tier housing + building housing) — captured-pop clamp.</summary>
    static int SettlementHousingCap(HexTile s) =>
        s == null ? 0 : Settlements.Get(s.Settle, s.SettleTier).Housing + s.SumBuildingHousing();

    public bool CanRecruit(HexTile settlement, UnitData.UnitType type, int armyIndex) =>
        CanRecruit(settlement, type, armyIndex, out _);

    /// <summary>All R5 recruitment gates (men model). <paramref name="reason"/> is a UI-facing block message.
    /// Returns true if at least one man of <paramref name="type"/> can be raised into this army.</summary>
    public bool CanRecruit(HexTile settlement, UnitData.UnitType type, int armyIndex, out string reason)
    {
        reason = null;
        if (!GameplayEnabled)                                          { reason = "not ready";        return false; }
        if (settlement == null || !settlement.IsOwned
            || settlement.SettleState != SlotState.Built)             { reason = "pick a settlement"; return false; }
        if (!HasBarracks(settlement))                                 { reason = "needs Barracks";    return false; }
        if (armyIndex < 0 || armyIndex >= _armies.Length
            || _armies[armyIndex] == null)                           { reason = "no army";           return false; }
        var army = _armies[armyIndex];
        if (army.IsBusy)                                              { reason = "army busy";         return false; }
        EnsurePendingArrays();

        // HARD men cap (8% of pop), across all armies, counting in-muster men. Room for ≥1 man.
        if (TotalMenOwned() + _pendingHumanMen + _pendingMageMen >= MobilizableMen)
                                                                     { reason = "men cap (8% pop)";  return false; }

        // Regiment-slot gate: a NEW regiment needs a free slot; growing an existing same-type
        // regiment is always allowed. Pending new-slot musters are reserved per army.
        bool hasSameType = FindLivingRegiment(army, type) != null;
        if (!hasSameType && army.RegimentCount + _pendingNewRegByArmy[armyIndex] >= RegimentSlots)
                                                                     { reason = "regiment slots full"; return false; }

        var cost = CostOf(type);
        if (type == UnitData.UnitType.Mage)
        {
            // SEPARATE mage gate (kept): mage MEN draw on MagePop (own cap) + cost Mana, ON TOP of
            // counting toward the 8% men cap above. Do NOT delete the Mana/MagePop economy.
            if (MagePop <= 0)                                        { reason = "no mage pop";        return false; }
            if (MagePopUsed + _pendingMageMen + 1 > MagePop)         { reason = "mage pop full";      return false; }
            if (LivingMageCount() + _pendingMageMen + 1 > Mathf.FloorToInt(MagePop * 0.40f))
                                                                     { reason = "mage cap (40%)";     return false; }
        }
        else
        {
            // Humans consume settlement pop 1:1 per man (soldiers count as population → pop-neutral).
            if (settlement.SettlePopulation < 1)                     { reason = "settlement pop low"; return false; }
        }
        if (!CanAffordRecruit(cost))                                 { reason = "can't afford";       return false; }
        return true;
    }

    /// <summary>R5 — raise a CHUNK of men into a regiment of <paramref name="type"/>: grows an existing
    /// same-type regiment or opens a new slot (fill-even default). Spends per-man cost × men + consumes
    /// settlement pop 1:1 now; the men join after a 5s muster.</summary>
    public void RaiseArmy(HexTile settlement, UnitData.UnitType type, int armyIndex)
    {
        if (!CanRecruit(settlement, type, armyIndex, out _)) return;
        var army = _armies[armyIndex];
        var cost = CostOf(type);
        EnsurePendingArrays();

        // How many men this tap actually adds — chunk, clamped by every live limit.
        int add = RecruitChunkMen();
        add = Mathf.Min(add, MobilizableMen - (TotalMenOwned() + _pendingHumanMen + _pendingMageMen));
        add = Mathf.Min(add, AffordableMen(cost));
        if (type == UnitData.UnitType.Mage)
        {
            int mageRoom = Mathf.Min(MagePop - MagePopUsed - _pendingMageMen,
                                     Mathf.FloorToInt(MagePop * 0.40f) - LivingMageCount() - _pendingMageMen);
            add = Mathf.Min(add, mageRoom);
        }
        else
        {
            add = Mathf.Min(add, settlement.SettlePopulation);
        }
        if (add <= 0) return;

        SpendRecruitMen(cost, add);
        if (type != UnitData.UnitType.Mage)
            settlement.SetSettlePopulation(settlement.SettlePopulation - add);

        bool willBeNew = FindLivingRegiment(army, type) == null;
        _pendingMenByArmy[armyIndex] += add;
        if (willBeNew) _pendingNewRegByArmy[armyIndex]++;
        if (type == UnitData.UnitType.Mage) _pendingMageMen += add; else _pendingHumanMen += add;
        _sim.Recompute(CapitalFounded, CastleTile);
        OnArmiesChanged?.Invoke();
        StartCoroutine(RaiseCoroutine(type, armyIndex, add, willBeNew, settlement));
    }

    /// <summary>R5 — recruit-by-COUNT API for the upcoming slider UI: train exactly <paramref name="men"/>
    /// men of <paramref name="type"/> into army <paramref name="armyIdx"/>'s matching regiment (or a new
    /// slot if one is free). Reuses every R5 gate/cost (8% MobilizableMen cap, RegimentSlots, the mage
    /// Mana+MagePop+40% gate, per-man cost + settlement-pop debit) via CanRecruit/AffordableMen. The
    /// settlement charged is the most-populous owned Barracks settlement. <paramref name="men"/> is
    /// CLAMPED to what's affordable/allowed; returns false if nothing could be raised. RaiseArmy still
    /// works unchanged (chunk-based tap path).</summary>
    public bool RecruitMen(int armyIdx, UnitData.UnitType type, int men)
    {
        if (men <= 0) return false;
        if (armyIdx < 0 || armyIdx >= _armies.Length || _armies[armyIdx] == null) return false;
        var army = _armies[armyIdx];

        // Pick the most-populous owned Barracks settlement so the per-man pop debit can be paid.
        HexTile settlement = null; int bestPop = -1;
        foreach (var s in RaisePoints())
            if (s.SettlePopulation > bestPop) { bestPop = s.SettlePopulation; settlement = s; }
        if (settlement == null) return false;

        // All shared R5 gates (barracks, army-busy, men cap, regiment slots, mage/pop, affordability).
        if (!CanRecruit(settlement, type, armyIdx, out _)) return false;
        EnsurePendingArrays();
        var cost = CostOf(type);

        // Clamp the requested count to every live limit (identical math to RaiseArmy's chunk path).
        int add = Mathf.Min(men, MobilizableMen - (TotalMenOwned() + _pendingHumanMen + _pendingMageMen));
        add = Mathf.Min(add, AffordableMen(cost));
        if (type == UnitData.UnitType.Mage)
        {
            int mageRoom = Mathf.Min(MagePop - MagePopUsed - _pendingMageMen,
                                     Mathf.FloorToInt(MagePop * 0.40f) - LivingMageCount() - _pendingMageMen);
            add = Mathf.Min(add, mageRoom);
        }
        else
        {
            add = Mathf.Min(add, settlement.SettlePopulation);
        }
        if (add <= 0) return false;

        SpendRecruitMen(cost, add);
        if (type != UnitData.UnitType.Mage)
            settlement.SetSettlePopulation(settlement.SettlePopulation - add);

        bool willBeNew = FindLivingRegiment(army, type) == null;
        _pendingMenByArmy[armyIdx] += add;
        if (willBeNew) _pendingNewRegByArmy[armyIdx]++;
        if (type == UnitData.UnitType.Mage) _pendingMageMen += add; else _pendingHumanMen += add;
        _sim.Recompute(CapitalFounded, CastleTile);
        OnArmiesChanged?.Invoke();
        StartCoroutine(RaiseCoroutine(type, armyIdx, add, willBeNew, settlement));
        return true;
    }

    IEnumerator RaiseCoroutine(UnitData.UnitType type, int armyIndex, int addMen, bool wasNewSlot,
                               HexTile trainSettlement)
    {
        int idx = armyIndex;
        float t = 5f;
        while (t > 0f)
        {
            if (_mover.IsArmyAlive(idx)) _mover.ShowAboveText(idx, $"Mustering: {Mathf.CeilToInt(t)}");
            t -= Time.deltaTime;
            yield return null;
        }
        if (_mover.IsArmyAlive(idx)) _mover.HideAboveText(idx);

        var army = _armies[idx];
        if (army != null)
        {
            var reg = FindLivingRegiment(army, type);
            if (reg != null) GrowRegiment(reg, addMen);                    // merge into existing same-type
            else if (army.RegimentCount < RegimentSlots)
                army.Units.Add(new UnitData(type, 1f, addMen));           // open the new slot now
            // else: slots filled while mustering (edge) — men are forfeited (pop already spent).
        }
        // Release the muster reservations.
        if (_pendingMenByArmy != null && _pendingMenByArmy[idx] > 0)
            _pendingMenByArmy[idx] = Mathf.Max(0, _pendingMenByArmy[idx] - addMen);
        if (wasNewSlot && _pendingNewRegByArmy != null && _pendingNewRegByArmy[idx] > 0)
            _pendingNewRegByArmy[idx]--;
        if (type == UnitData.UnitType.Mage) _pendingMageMen = Mathf.Max(0, _pendingMageMen - addMen);
        else                                _pendingHumanMen = Mathf.Max(0, _pendingHumanMen - addMen);

        // R5 (Part B) — LAZY placement: an unplaced / wiped army that now has men appears in the
        // settlement's REGION on a FREE tile (no stacking on another army's tile). First muster only.
        if (army != null && army.TotalMen > 0 && (army.CurrentTile == null || !_mover.IsArmyAlive(idx)))
        {
            var tile = FindFreeTileInRegion(trainSettlement?.Group, trainSettlement);
            army.CurrentTile = tile;
            if (tile != null) _mover.SpawnAt(idx, tile);
        }

        RefreshParked(idx);
        _sim.Recompute(CapitalFounded, CastleTile);
        OnArmiesChanged?.Invoke();
    }

    /// <summary>R5 (Part B) — pick a FREE land tile to lazily place a freshly-mustered army.
    /// Prefers the trained settlement's own tile; otherwise the closest free tile in its region.
    /// "Free" = passable, non-mountain, non-lake, and not already holding another army (no stacking).
    /// Garrisons live only on UNOWNED territory and the trained region is owned, so no garrison clash.</summary>
    HexTile FindFreeTileInRegion(TerritoryGroup region, HexTile preferred)
    {
        var occ = new HashSet<HexTile>();
        foreach (var a in _armies) if (a?.CurrentTile != null) occ.Add(a.CurrentTile);
        bool Free(HexTile h) => h != null && h.IsPassable && !h.IsMountain && h.LakeBody == null && !occ.Contains(h);

        if (Free(preferred)) return preferred;
        if (region == null)  return null;   // preferred is occupied & no region to search ⇒ leave unplaced

        HexTile best = null; float bd = float.MaxValue;
        foreach (var m in region.Members)
        {
            if (!Free(m)) continue;
            float d = preferred != null
                ? Vector3.Distance(m.transform.position, preferred.transform.position) : 0f;
            if (d < bd) { bd = d; best = m; }
        }
        return best;   // null ⇒ region saturated; muster leaves the army unplaced and retries next time
    }

    /// <summary>R5 — grow a regiment by <paramref name="men"/>: bumps Men + MaxHP and tops up HP for the new men.</summary>
    static void GrowRegiment(UnitData reg, int men)
    {
        if (reg == null || men <= 0) return;
        reg.Men  += men;
        reg.MaxHP = reg.Men * reg.PerManHP;
        reg.CurrentHP = Mathf.Min(reg.MaxHP, reg.CurrentHP + men * reg.PerManHP);
    }

    /// <summary>R5 — shrink a regiment by <paramref name="men"/> (drops Men/MaxHP/HP); 0 men ⇒ dead (pruned by caller).</summary>
    static void ShrinkRegiment(UnitData reg, int men)
    {
        if (reg == null || men <= 0) return;
        reg.Men   = Mathf.Max(0, reg.Men - men);
        reg.MaxHP = reg.Men * reg.PerManHP;
        reg.CurrentHP = reg.Men <= 0 ? 0f : Mathf.Min(reg.CurrentHP, reg.MaxHP);
    }

    /// <summary>R5 — disband <paramref name="chunks"/> chunk(s) of men from this army's <paramref name="type"/>
    /// regiment. Refunds 50% of the disbanded men as population; in-battle/moving armies are guarded.</summary>
    public void DisbandFromArmy(int armyIndex, UnitData.UnitType type, int chunks)
    {
        if (armyIndex < 0 || armyIndex >= _armies.Length) return;
        var army = _armies[armyIndex]; if (army == null) return;
        if (army.IsBusy) return;   // don't mutate an army that's in battle/moving
        var reg = FindLivingRegiment(army, type); if (reg == null) return;
        int removeMen = Mathf.Min(reg.Men, Mathf.Max(1, chunks) * RecruitChunkMen());
        if (removeMen <= 0) return;
        ShrinkRegiment(reg, removeMen);
        army.Units.RemoveAll(u => !u.IsAlive);   // prune an emptied regiment slot
        RefundDisbandedMen(type, removeMen, army.CurrentTile);
        RefreshParked(armyIndex);
        _sim.Recompute(CapitalFounded, CastleTile);
        OnArmiesChanged?.Invoke();
    }

    /// <summary>R5 — disband exactly <paramref name="men"/> men of <paramref name="type"/> from army
    /// <paramref name="armyIdx"/>'s matching regiment (count-based sibling of RecruitMen, for the slider UI).
    /// Clamps to the regiment's current Men, prunes the slot if it empties, and refunds via the SAME policy
    /// as DisbandFromArmy (RefundDisbandedMen → 50% as population, humans only, round-half-up). In-battle /
    /// moving armies are guarded. Returns false if nothing could be disbanded.</summary>
    public bool DisbandMen(int armyIdx, UnitData.UnitType type, int men)
    {
        if (men <= 0) return false;
        if (armyIdx < 0 || armyIdx >= _armies.Length) return false;
        var army = _armies[armyIdx]; if (army == null) return false;
        if (army.IsBusy) return false;                              // don't mutate an army in battle/moving
        var reg = FindLivingRegiment(army, type); if (reg == null) return false;
        int removeMen = Mathf.Min(reg.Men, men);
        if (removeMen <= 0) return false;
        ShrinkRegiment(reg, removeMen);
        army.Units.RemoveAll(u => !u.IsAlive);                      // prune an emptied regiment slot
        RefundDisbandedMen(type, removeMen, army.CurrentTile);
        RefreshParked(armyIdx);
        _sim.Recompute(CapitalFounded, CastleTile);
        OnArmiesChanged?.Invoke();
        return true;
    }

    /// <summary>R5 — disband <paramref name="chunks"/> chunk(s) of men, each from the army with the most men
    /// (its largest regiment). Refunds 50% as population.</summary>
    public void DisbandEven(int chunks)
    {
        for (int k = 0; k < chunks; k++)
        {
            int best = -1, bestMen = 0;
            for (int i = 0; i < _armies.Length; i++)
            {
                var a = _armies[i]; if (a == null || a.IsBusy) continue;   // skip in-battle armies
                if (a.TotalMen > bestMen) { bestMen = a.TotalMen; best = i; }
            }
            if (best < 0) break;
            var army = _armies[best];
            UnitData biggest = null;
            foreach (var u in army.Units) if (u.IsAlive && (biggest == null || u.Men > biggest.Men)) biggest = u;
            if (biggest == null) break;
            int removeMen = Mathf.Min(biggest.Men, RecruitChunkMen());
            ShrinkRegiment(biggest, removeMen);
            army.Units.RemoveAll(u => !u.IsAlive);
            RefundDisbandedMen(biggest.Type, removeMen, army.CurrentTile);
        }
        for (int i = 0; i < _armies.Length; i++) RefreshParked(i);
        _sim.Recompute(CapitalFounded, CastleTile);
        OnArmiesChanged?.Invoke();
    }

    /// <summary>R5 — return 50% of disbanded MEN as population (humans only) to the nearest owned settlement.</summary>
    void RefundDisbandedMen(UnitData.UnitType type, int men, HexTile near)
    {
        if (type == UnitData.UnitType.Mage) return;   // mage-pop is derived; nothing to return
        var s = FindNearestOwnedSettlement(near) ?? CastleTile;
        if (s == null) return;
        int back = Mathf.FloorToInt(men * 0.5f + 0.5f);   // round-half-up
        if (back > 0) s.SetSettlePopulation(s.SettlePopulation + back);
    }

    // ── Economy: occupancy-scaled income / population tick (every 5s) ───────────
    // The realm economy now lives in RealmSim (render-free). GameManager keeps the 5s
    // cadence + all the build/recruit FLOW methods (they retarget _sim's fields via the
    // forwarding properties above); each step is _sim.Tick(), and immediate recomputes
    // after found/build/abandon are _sim.Recompute(CapitalFounded, CastleTile).

    IEnumerator IncomeCoroutine()
    {
        while (true)
        {
            yield return new WaitForSeconds(5f);
            if (!GameplayEnabled) continue;
            _sim.Tick();
        }
    }

    // ── Wall construction (capital perimeter — gated behind a founded capital) ──

    public bool CanBuildWall() => CapitalFounded && CurrentWallState == WallState.NotBuilt
                                  && Stone >= 10 && Wood >= 15;

    public void BuildWall()
    {
        if (!CanBuildWall() || !GameplayEnabled) return;
        Stone -= 10; Wood -= 15;
        OnResourcesChanged?.Invoke(Food, Wood, Stone, Gold, Mana);
        CurrentWallState = WallState.UnderConstruction;
        OnWallStateChanged?.Invoke(CurrentWallState, 5);
        StartCoroutine(WallCoroutine());
    }

    IEnumerator WallCoroutine()
    {
        float remaining = 5f;
        while (remaining > 0f)
        {
            OnWallStateChanged?.Invoke(CurrentWallState, Mathf.CeilToInt(remaining));
            remaining -= Time.deltaTime;
            yield return null;
        }
        CurrentWallState = WallState.Built;
        if (CastleTile != null) CastleTile.ShowWall(true);
        OnWallStateChanged?.Invoke(CurrentWallState, 0);
    }

    // ── Battle bonuses (settlement DefenceBonus only; districts removed) ────────

    void ComputeMilitaryBonuses(List<HexTile> hexes, out float atkMult, out float defMult)
    {
        float def = 0f;
        if (hexes != null)
            foreach (var h in hexes)
            {
                if (h == null || h.SettleState != SlotState.Built) continue;
                if (h.SettleStarving) continue;   // deactivated Keep grants no defence (B1)
                def += Settlements.Get(h.Settle, h.SettleTier).DefenceBonus;
                def += h.SumBuildingDefence();    // R2 — Walls etc. add to the same additive pool
            }
        atkMult = 1f;                              // settlements give no attack bonus in P1
        defMult = Mathf.Min(1f + def, 2.5f);       // clamp kept (audit-verified)
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    static HexTile FindNearestLandNeighbor(HexTile tile)
    {
        foreach (var nb in tile.Neighbors)
            if (nb.IsPassable && !nb.IsMountain) return nb;   // don't start an army on a foothill
        return null;
    }

    static void SetupCamera()
    {
        Camera cam = Camera.main ?? FindFirstObjectByType<Camera>();
        if (cam == null) return;

        cam.transform.rotation = Quaternion.Euler(50f, 45f, 0f);
        cam.transform.position = new Vector3(-94f, 159f, -94f);
        cam.orthographic       = true;
        cam.orthographicSize   = 100f;
        cam.clearFlags         = CameraClearFlags.SolidColor;
        cam.backgroundColor    = new Color(0.03f, 0.08f, 0.26f);

        if (cam.GetComponent<CameraController>() == null)
            cam.gameObject.AddComponent<CameraController>();
    }
}
