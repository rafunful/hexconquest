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
public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }

    // ── Player ────────────────────────────────────────────────────────────────
    public string PlayerName    { get; private set; } = "";
    public int    Food          { get; private set; }
    public int    Wood          { get; private set; }
    public int    Stone         { get; private set; }
    public int    Gold          { get; private set; }   // money currency — produced by settlements, pays upgrades
    public int    Mana          { get; private set; }   // magic pool — fed by Magic Towers (R3); 0 for now

    // ── Population / military capacity (P1) ─────────────────────────────────────
    public const int ARMY_CAP_BASE = 12;
    const int   MIN_CORE_POP = 1;
    const float GROWTH = 0.05f, EMIGRATE = 0.10f;

    public int People  { get; private set; }
    public int PopCap  { get; private set; }
    public int ArmyCap { get; private set; } = ARMY_CAP_BASE;

    // ── R4: mage population pool (separate from human People) ────────────────────
    /// <summary>Mage-population pool = floor(TotalPopulation / 100). Mages are raised from this.</summary>
    public int MagePop { get; private set; }
    /// <summary>Mage-pop currently consumed by living mages across all armies.</summary>
    public int MagePopUsed => LivingMageCount();
    /// <summary>R4 fix: total human population = settlement civilians (People) + living human SOLDIERS.
    /// Spec "raised units count in population": the 10% army cap is off this total (so recruiting a
    /// civilian into the army is pop-neutral and the cap doesn't shrink). People stays civilian-only
    /// for occupancy-scaled income (soldiers don't work settlements).</summary>
    public int TotalPopulation => People + LivingHumanCount();
    /// <summary>Realm soft-cap on raisable HUMAN units: min(ArmyCap, 10% of TotalPopulation). UI readout.</summary>
    public int MaxRaisable => Mathf.Min(ArmyCap, Mathf.FloorToInt(TotalPopulation * 0.10f));
    // R4 fix (B1): recruits in their 5s muster aren't in army.Units yet — track pending so the
    // 6/ArmyCap/10%/mage gates count them (else spam-clicking Raise busts the caps).
    int[] _pendingByArmy;
    int   _pendingHuman, _pendingMage;
    /// <summary>Keeps temporarily deactivated this tick because the realm can't feed them.</summary>
    public int StarvingKeeps { get; private set; }

    public bool CapitalFounded { get; private set; }

    // ── Per-army state ────────────────────────────────────────────────────────
    public class ArmyData
    {
        public HexTile       CurrentTile;
        public bool          IsBusy;
        public readonly int  Index;
        public List<UnitData> Units = new List<UnitData>();
        public bool IsAlive => Units.Exists(u => u.IsAlive);
        public bool    IsCamped;       // temporary camp established
        public HexTile CampTile;       // tile the camp sits on
        public ArmyData(int idx) { Index = idx; }
    }

    private ArmyData[] _armies = new ArmyData[2];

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

    static bool PointerOverUI() =>
        UnityEngine.EventSystems.EventSystem.current != null &&
        UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject();

    public void NotifyHexHover(HexTile tile) => OnHexHovered?.Invoke(tile);

    // ── Lifecycle ─────────────────────────────────────────────────────────────

    void Awake()
    {
        if (Instance != null) { Destroy(gameObject); return; }
        Instance = this;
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
        Food = 500; Wood = 500; Stone = 500; Gold = 500; Mana = 0;
        OnResourcesChanged?.Invoke(Food, Wood, Stone, Gold, Mana);
        OnPopulationChanged?.Invoke(People, PopCap, ArmyCap);

        StartCoroutine(IncomeCoroutine());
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
        if (tile   != null) { OnTileClicked(tile); return; }
        ClearSelection();
    }

    // ── Army selection ────────────────────────────────────────────────────────

    public void SelectArmy(int idx)
    {
        if (idx < 0 || idx >= _armies.Length) return;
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

    /// <summary>Found Capital I on the chosen hex (free, ~8s); claims it, then spawns the 2 armies adjacent.</summary>
    public void FoundCapital(HexTile hex)
    {
        if (!CanFoundCapital(hex)) return;
        _founding = true;
        var t1 = Settlements.Get(SettleKind.Capital, 1);
        hex.SetSettlementConstruction(SettleKind.Capital, 1, t1.UpgradeSeconds);
        OnCapitalSitePicked?.Invoke(null);   // hide the Found-Capital button
        OnSettlementChanged?.Invoke(hex, SettleKind.Capital, 1, SlotState.UnderConstruction,
                                    Mathf.CeilToInt(t1.UpgradeSeconds));
        StartCoroutine(FoundCapitalCoroutine(hex));
    }

    IEnumerator FoundCapitalCoroutine(HexTile tile)
    {
        // The settlement's own BuildingConstructionFX shows the countdown above the site.
        float t = tile.SettleTimeRemaining;
        while (t > 0f) { tile.SettleTimeRemaining = t; t -= Time.deltaTime; yield return null; }

        tile.SetSettlementBuilt(1);   // builds the Capital visual + sets HasCastle on THIS tile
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

        SpawnStartingArmies(tile);   // the 2 armies appear on adjacent land now

        // "Here's your capital" — glide the camera to the new capital + its armies.
        var cam = Camera.main;
        var cc  = cam != null ? cam.GetComponent<CameraController>() : null;
        cc?.FocusHex(tile, 18f, 0.7f);

        _founding = false;
        RecomputePopulation();

        // Open the capital scroll on the freshly founded tile.
        SelectedTile = tile;
        OnTileSelected?.Invoke(tile);
    }

    /// <summary>Spawns the two starting armies on passable land adjacent to the founded capital.
    /// R4 — armies start EMPTY (no units); the player raises units from a Barracks settlement.</summary>
    void SpawnStartingArmies(HexTile capital)
    {
        _armies[0] = new ArmyData(0);
        _armies[1] = new ArmyData(1);
        // R4: no CreateDefaultArmy — Units lists start empty (ArmyData ctor already inits them).

        var spots = new List<HexTile>();
        foreach (var nb in capital.Neighbors)
            if (nb.IsPassable && !nb.IsMountain && nb.LakeBody == null) spots.Add(nb);

        HexTile s0 = spots.Count > 0 ? spots[0] : capital;
        HexTile s1 = spots.Count > 1 ? spots[1] : s0;
        _armies[0].CurrentTile = s0;
        _armies[1].CurrentTile = s1;
        _mover.SpawnAt(0, s0);
        _mover.SpawnAt(1, s1);
        SelectArmy(0);
    }

    // ── Settlements: build (tier 1) + upgrade ───────────────────────────────────

    public bool IsSettled(HexTile t) => t != null && (t.HasCastle || t.WholeHexBuilt);

    public bool CanBuildSettlement(SettleKind kind, HexTile hex)
    {
        if (!GameplayEnabled || hex == null) return false;
        if (!hex.IsOwned || !hex.IsPassable || hex.LakeBody != null) return false;   // IsWall excluded by IsPassable
        if (hex.HasSettlement) return false;
        if (hex.HasAnyPlotStructure) return false;   // R3 — a developed (plots) hex can't also be settled
        if (kind == SettleKind.Mine)                                    // mines only on passable foothills
            return hex.IsMountain && CanAffordTier(EffectiveCost(SettleKind.Mine, 1, hex));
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
        hex.SetSettlementConstruction(kind, 1, t1.UpgradeSeconds);
        OnSettlementChanged?.Invoke(hex, kind, 1, SlotState.UnderConstruction, Mathf.CeilToInt(t1.UpgradeSeconds));
        StartCoroutine(SettlementBuildCoroutine(hex, kind, 1));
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
        hex.SetSettlementUpgrading(next, nt.UpgradeSeconds);
        OnSettlementChanged?.Invoke(hex, hex.Settle, next, SlotState.UnderConstruction, Mathf.CeilToInt(nt.UpgradeSeconds));
        StartCoroutine(SettlementBuildCoroutine(hex, hex.Settle, next));
    }

    IEnumerator SettlementBuildCoroutine(HexTile hex, SettleKind kind, int targetTier)
    {
        while (hex.SettleState == SlotState.UnderConstruction && hex.SettleTimeRemaining > 0f)
        {
            OnSettlementChanged?.Invoke(hex, kind, targetTier, SlotState.UnderConstruction,
                                        Mathf.CeilToInt(hex.SettleTimeRemaining));
            hex.SettleTimeRemaining -= Time.deltaTime;
            yield return null;
        }
        if (hex.SettleState != SlotState.UnderConstruction) yield break;   // cancelled
        hex.SetSettlementBuilt(targetTier);
        OnSettlementChanged?.Invoke(hex, kind, targetTier, SlotState.Built, 0);

        // If an idle army is standing on this freshly-built settlement, raise its banner.
        for (int i = 0; i < _armies.Length; i++)
            if (_armies[i] != null && !_armies[i].IsBusy && _armies[i].CurrentTile == hex)
                RefreshParked(i);

        RecomputePopulation();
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
        RecomputePopulation();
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

    public bool CanBuildBuilding(HexTile hex, BuildingKind kind)
    {
        if (!GameplayEnabled || hex == null) return false;
        if (!hex.IsOwned || hex.SettleState != SlotState.Built) return false;
        // kind must be offered by this shell (Mine→none, Town/Keep→universal, Capital→+capital)
        var avail = BuildingCatalog.AvailableFor(hex.Settle);
        bool offered = false;
        for (int i = 0; i < avail.Count; i++) if (avail[i] == kind) { offered = true; break; }
        if (!offered) return false;
        if (hex.GetBuilding(kind) != null) return false;          // one of each kind
        if (hex.BuildingCount >= hex.BuildingSlotCap) return false; // slot cap
        return CanAffordBuilding(BuildingCatalog.Get(kind, 1));
    }

    public void StartBuilding(HexTile hex, BuildingKind kind)
    {
        if (!CanBuildBuilding(hex, kind)) return;
        var d = BuildingCatalog.Get(kind, 1);
        SpendBuilding(d);
        var b = new SettlementBuilding
        {
            Kind = kind, Level = 1, State = SlotState.UnderConstruction, TimeRemaining = d.BuildSeconds,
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
        b.TimeRemaining = d.BuildSeconds;
        OnBuildingsChanged?.Invoke(hex);
        StartCoroutine(BuildingConstructionCoroutine(hex, b, next));
    }

    IEnumerator BuildingConstructionCoroutine(HexTile hex, SettlementBuilding b, int targetLevel)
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
        RecomputePopulation();   // Housing buildings raise PopCap immediately
        OnBuildingsChanged?.Invoke(hex);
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
        return CanAffordStructure(StructureCatalog.Get(kind, 1));
    }

    public void StartStructure(HexTile hex, int slot, StructureKind kind)
    {
        if (!CanBuildStructure(hex, slot, kind)) return;
        var d = StructureCatalog.Get(kind, 1);
        SpendStructure(d);
        var s = new SmallHexStructure
        {
            Kind = kind, Level = 1, State = SlotState.UnderConstruction, TimeRemaining = d.BuildSeconds,
            BuildDuration = d.BuildSeconds, IsUpgrading = false,   // R3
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
        return CanAffordStructure(StructureCatalog.Get(s.Kind, next));
    }

    public void StartUpgradeStructure(HexTile hex, int slot)
    {
        if (!CanUpgradeStructure(hex, slot)) return;
        var s    = hex.GetSlot(slot);
        int next = s.Level + 1;
        var d    = StructureCatalog.Get(s.Kind, next);
        SpendStructure(d);
        s.State         = SlotState.UnderConstruction;
        s.TimeRemaining = d.BuildSeconds;
        s.BuildDuration = d.BuildSeconds;   // R3 — progress-bar denominator
        s.IsUpgrading   = true;             // R3 — cancel reverts (does NOT clear) an upgrade
        OnStructuresChanged?.Invoke(hex);
        StartCoroutine(StructureConstructionCoroutine(hex, s, next));
    }

    IEnumerator StructureConstructionCoroutine(HexTile hex, SmallHexStructure s, int targetLevel)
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
        if (housingChanged) RecomputePopulation();   // Village housing raises PopCap immediately
        OnStructuresChanged?.Invoke(hex);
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
            hex.SetSlot(slot, null);           // never built — clear the plot
        }

        OnResourcesChanged?.Invoke(Food, Wood, Stone, Gold, Mana);
        OnStructuresChanged?.Invoke(hex);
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
        });
    }

    /// <summary>Park or un-park army <paramref name="idx"/> based on whether it sits idle on a settlement.</summary>
    void RefreshParked(int idx)
    {
        var army = _armies[idx];
        if (army == null) return;
        // R4 — an empty army (0 units) shows no banner; only park a living army on a settlement.
        _mover.SetParkedOnSettlement(idx, !army.IsBusy && army.IsAlive && IsSettled(army.CurrentTile));
    }

    // ── Army action bar: Move / Camp / Occupy ───────────────────────────────────
    private const float SEC_PER_HEX = 0.45f;
    private bool _moveArmed;

    public void ArmMove() { _moveArmed = !ActiveArmy.IsBusy; if (!_moveArmed) ClearMovePath(); }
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
        return Mathf.Max(1, Mathf.CeilToInt(steps * SEC_PER_HEX));
    }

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
        });
    }

    void LaunchBattle(ArmyData army, TerritoryGroup group)
    {
        BattleContext.Reset();
        BattleContext.AttackerArmyIndex = army.Index;
        BattleContext.AttackerUnits     = army.Units;
        BattleContext.DefenderUnits     = group.Garrison;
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

        ComputeMilitaryBonuses(BattleContext.AttackerAllHexes, out var aAtk, out var aDef);
        BattleContext.AttackerAttackMult  = aAtk;
        BattleContext.AttackerDefenceMult = aDef;
        BattleContext.AttackerHasVision   = false;   // no vision/tower system in P1

        var bmGO = new GameObject("BattleManager");
        DontDestroyOnLoad(bmGO);
        var bm   = bmGO.AddComponent<BattleManager>();
        bm.Begin(
            won      => OnBattleComplete(army, group, won),
            onRetreat: () => OnBattleRetreat(army));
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
        army.Units.RemoveAll(u => !u.IsAlive);
        OnArmiesChanged?.Invoke();   // R4 — roster changed (casualties)

        if (won)
        {
            AwardCombatPayout(army, group);   // R4 — plunder + captured population
            group.SetBeastDefeated();
            OnTileSelected?.Invoke(SelectedTile ?? army.CurrentTile);
            StartCoroutine(ConquestCoroutine(army, group));
        }
        else
        {
            _mover.DespawnArmy(army.Index);
            army.IsBusy = false;
            if (SelectedTile != null) OnTileSelected?.Invoke(SelectedTile);
        }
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

    /// <summary>R4 — on a won battle: plunder per defeated garrison unit + a one-time clear bonus,
    /// plus captured population added (clamped to housing) to the nearest owned settlement.</summary>
    void AwardCombatPayout(ArmyData army, TerritoryGroup group)
    {
        var defenders = BattleContext.DefenderUnits;
        int n = 0;
        if (defenders != null)
            foreach (var u in defenders) if (!u.IsAlive) n++;
        if (n <= 0) return;

        Gold += n * 6 + 25;   // +6 Gold/kill +25 one-time clear bonus
        Food += n * 4;
        Wood += n * 6;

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
        RecomputePopulation();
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
        });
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
        switch (type)
        {
            case UnitData.UnitType.Swordsman: return new RecruitCost { Food = 15, Wood = 15, Pop = 1 };
            case UnitData.UnitType.Spearman:  return new RecruitCost { Food = 10, Wood = 20, Pop = 1 };
            case UnitData.UnitType.Archer:    return new RecruitCost { Food = 10, Wood = 25, Pop = 1 };
            case UnitData.UnitType.Knight:    return new RecruitCost { Food = 30, Wood = 20, Gold = 20, Pop = 2 };
            case UnitData.UnitType.Siege:     return new RecruitCost { Wood = 40, Stone = 40, Gold = 30, Pop = 1 };
            default: /* Mage */               return new RecruitCost { Mana = 60, Pop = 1 };   // Pop = 1 MagePop
        }
    }

    bool CanAffordRecruit(RecruitCost c) =>
        Food >= c.Food && Wood >= c.Wood && Stone >= c.Stone && Gold >= c.Gold && Mana >= c.Mana;

    void SpendRecruit(RecruitCost c)
    {
        Food  = Mathf.Max(0, Food  - c.Food);
        Wood  = Mathf.Max(0, Wood  - c.Wood);
        Stone = Mathf.Max(0, Stone - c.Stone);
        Gold  = Mathf.Max(0, Gold  - c.Gold);
        Mana  = Mathf.Max(0, Mana  - c.Mana);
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

    int LivingMageCount()
    {
        int n = 0;
        for (int i = 0; i < _armies.Length; i++)
        {
            var a = _armies[i]; if (a == null) continue;
            foreach (var u in a.Units) if (u.IsAlive && u.Type == UnitData.UnitType.Mage) n++;
        }
        return n;
    }

    int LivingHumanCount()
    {
        int n = 0;
        for (int i = 0; i < _armies.Length; i++)
        {
            var a = _armies[i]; if (a == null) continue;
            foreach (var u in a.Units) if (u.IsAlive && u.Type != UnitData.UnitType.Mage) n++;
        }
        return n;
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

    /// <summary>All R4 recruitment gates. <paramref name="reason"/> carries a UI-facing block message.</summary>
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
        _pendingByArmy ??= new int[_armies.Length];
        // R4 fix (B1): include in-muster recruits (pending) so rapid Raise clicks can't bust caps.
        if (TotalUnitsOwned() + _pendingHuman + _pendingMage >= ArmyCap) { reason = "army cap reached"; return false; }
        if (army.Units.FindAll(u => u.IsAlive).Count + _pendingByArmy[armyIndex] >= 6)
                                                                     { reason = "army full (6)";      return false; }

        var cost = CostOf(type);
        if (type == UnitData.UnitType.Mage)
        {
            if (MagePop <= 0)                                        { reason = "no mage pop";        return false; }
            if (MagePopUsed + _pendingMage + 1 > MagePop)            { reason = "mage pop full";      return false; }
            if (LivingMageCount() + _pendingMage + 1 > Mathf.FloorToInt(MagePop * 0.40f))
                                                                     { reason = "mage cap (40%)";     return false; }
        }
        else
        {
            if (LivingHumanCount() + _pendingHuman + 1 > Mathf.FloorToInt(TotalPopulation * 0.10f))
                                                                     { reason = "pop cap (10%)";      return false; }
            if (settlement.SettlePopulation < cost.Pop)             { reason = "settlement pop low";  return false; }
        }
        if (!CanAffordRecruit(cost))                                 { reason = "can't afford";       return false; }
        return true;
    }

    /// <summary>Spend the cost + consume population now, then add the unit after a 5s muster (R4).</summary>
    public void RaiseArmy(HexTile settlement, UnitData.UnitType type, int armyIndex)
    {
        if (!CanRecruit(settlement, type, armyIndex, out _)) return;
        var cost = CostOf(type);
        SpendRecruit(cost);
        // Consume population: humans leave the chosen settlement's pool; mages draw on MagePop
        // (which is derived from People, so it frees automatically when the mage is disbanded/dies).
        if (type != UnitData.UnitType.Mage)
            settlement.SetSettlePopulation(settlement.SettlePopulation - cost.Pop);
        // R4 fix (B1): reserve this recruit while it musters so caps count it.
        _pendingByArmy ??= new int[_armies.Length];
        _pendingByArmy[armyIndex]++;
        if (type == UnitData.UnitType.Mage) _pendingMage++; else _pendingHuman++;
        RecomputePopulation();
        OnArmiesChanged?.Invoke();
        StartCoroutine(RaiseCoroutine(type, armyIndex));
    }

    IEnumerator RaiseCoroutine(UnitData.UnitType type, int armyIndex)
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
        if (army != null) army.Units.Add(new UnitData(type));
        // R4 fix (B1): muster done — release the reservation (the unit now counts as a real one).
        if (_pendingByArmy != null && _pendingByArmy[idx] > 0) _pendingByArmy[idx]--;
        if (type == UnitData.UnitType.Mage) { if (_pendingMage > 0) _pendingMage--; }
        else                                { if (_pendingHuman > 0) _pendingHuman--; }
        RefreshParked(idx);
        RecomputePopulation();
        OnArmiesChanged?.Invoke();
    }

    /// <summary>Disband up to <paramref name="count"/> units of <paramref name="type"/> from one army.
    /// Returns 50% of their population to the nearest owned settlement; upkeep stops automatically.</summary>
    public void DisbandFromArmy(int armyIndex, UnitData.UnitType type, int count)
    {
        if (armyIndex < 0 || armyIndex >= _armies.Length) return;
        var army = _armies[armyIndex]; if (army == null) return;
        if (army.IsBusy) return;   // R4 fix (R3): don't mutate an army that's in battle/moving
        int removed = 0;
        for (int i = army.Units.Count - 1; i >= 0 && removed < count; i--)
            if (army.Units[i].Type == type) { army.Units.RemoveAt(i); removed++; }
        if (removed == 0) return;
        RefundDisbanded(type, removed, army.CurrentTile);
        RefreshParked(armyIndex);
        RecomputePopulation();
        OnArmiesChanged?.Invoke();
    }

    /// <summary>Disband <paramref name="count"/> units spread evenly (drains the largest army first).</summary>
    public void DisbandEven(int count)
    {
        for (int k = 0; k < count; k++)
        {
            int best = -1, bestN = 0;
            for (int i = 0; i < _armies.Length; i++)
            {
                var a = _armies[i]; if (a == null || a.IsBusy) continue;   // R4 fix (R3): skip in-battle armies
                if (a.Units.Count > bestN) { bestN = a.Units.Count; best = i; }
            }
            if (best < 0) break;
            var army = _armies[best];
            var u = army.Units[army.Units.Count - 1];
            army.Units.RemoveAt(army.Units.Count - 1);
            RefundDisbanded(u.Type, 1, army.CurrentTile);
        }
        for (int i = 0; i < _armies.Length; i++) RefreshParked(i);
        RecomputePopulation();
        OnArmiesChanged?.Invoke();
    }

    /// <summary>Return 50% of disbanded population (humans only) to the nearest owned settlement.</summary>
    void RefundDisbanded(UnitData.UnitType type, int removed, HexTile near)
    {
        if (type == UnitData.UnitType.Mage) return;   // mage-pop is derived; nothing to return
        var s = FindNearestOwnedSettlement(near) ?? CastleTile;
        if (s == null) return;
        // R4 fix (B2): round-half-up so disbanding a single 1-pop unit returns pop (floor gave 0).
        int back = Mathf.FloorToInt(CostOf(type).Pop * removed * 0.5f + 0.5f);
        if (back > 0) s.SetSettlePopulation(s.SettlePopulation + back);
    }

    // ── Economy: occupancy-scaled income / population tick (every 5s) ───────────

    static int RoundUp(float x) => Mathf.FloorToInt(x + 0.5f);   // round-half-up (audit M3)

    IEnumerator IncomeCoroutine()
    {
        while (true)
        {
            yield return new WaitForSeconds(5f);
            if (!GameplayEnabled) continue;
            Tick();
        }
    }

    // Aggregated realm economy for one evaluation. Settlement income/housing/upkeep are
    // pre-workforce. activeUpkeep/armyCapBonus already exclude Keeps deactivated by the B1
    // pass; that pass also marks HexTile.SettleStarving. (Resource-tile harvest removed in R0;
    // extractors restore Food/Wood/Stone income in R3.)
    struct RealmAgg
    {
        public int BaseFood, BaseGold, BaseStone, Housing, ArmyCapBonus, ActiveUpkeep, Starving;
        public int People;     // R1 — Σ per-settlement population over owned built settlements
        public int BaseMana;   // R2 — Σ building Mana/tick (applied FLAT in Tick, not pop-driven)
        // R3 — Σ plot-structure yields (extractors). FLAT — applied AFTER occupancy in Tick.
        public int FlatFood, FlatWood, FlatStone, FlatMana;
    }

    /// <summary>
    /// Walks all owned tiles, sums settlement economy, and runs the B1 deactivation pass
    /// (hungriest Keeps off until ΣFoodIncome ≥ ΣActiveUpkeepFood). When <paramref name="mark"/>
    /// is true it writes HexTile.SettleStarving so battle defence + army cap stay consistent.
    /// </summary>
    RealmAgg AggregateRealm(bool mark)
    {
        var a = new RealmAgg();
        int capUpkeep = 0, capArmyCap = 0;
        var keepTiles = new List<HexTile>();
        var keepUpk   = new List<int>();
        var keepCap   = new List<int>();

        foreach (var grp in _grid.AllGroups())
        {
            if (!grp.IsOwned) continue;
            foreach (var m in grp.Members)
            {
                if (m.SettleState != SlotState.Built) continue;
                var s = Settlements.Get(m.Settle, m.SettleTier);
                a.BaseFood  += s.FoodIncome;
                a.BaseGold  += s.GoldIncome;
                a.BaseStone += s.StoneIncome;   // 0 for all non-Mine trees
                a.Housing   += s.Housing;
                a.People    += m.SettlePopulation;   // R1 — kingdom People is the sum of per-settlement pools

                // R2 — fold this settlement's BUILT internal buildings (additive modifiers).
                // Guard on BuildingCount so the lazy list never allocates for plain settlements.
                if (m.BuildingCount > 0)
                    foreach (var b in m.Buildings)
                    {
                        if (b.State != SlotState.Built) continue;
                        var bd = BuildingCatalog.Get(b.Kind, b.Level);
                        a.BaseFood += bd.FoodPerTick;
                        a.BaseGold += bd.GoldPerTick;
                        a.BaseMana += bd.ManaPerTick;
                        a.Housing  += bd.HousingBonus;
                        capArmyCap += bd.ArmyCapBonus;   // building army cap is always-active (not B1-gated)
                    }

                if (m.Settle == SettleKind.Keep)
                {
                    keepTiles.Add(m); keepUpk.Add(s.UpkeepFood); keepCap.Add(s.ArmyCapBonus);
                }
                else
                {
                    // Capital + Mine: always-active upkeep (small/net-positive), not subject to B1.
                    capArmyCap += s.ArmyCapBonus;
                    capUpkeep  += s.UpkeepFood;
                }
            }
        }

        // R3 — second walk over ALL owned hexes: fold built PLOT structures (extractors / villages).
        // Yields are FLAT (added post-occupancy in Tick); Village Housing raises the realm cap.
        // Settlement hexes carry no plot structures, but guard anyway (BuiltStructureCount==0 skips).
        foreach (var grp in _grid.AllGroups())
        {
            if (!grp.IsOwned) continue;
            foreach (var m in grp.Members)
            {
                if (m.HasSettlement || m.BuiltStructureCount == 0) continue;
                a.FlatFood  += m.SumStructureFood();
                a.FlatWood  += m.SumStructureWood();
                a.FlatStone += m.SumStructureStone();
                a.FlatMana  += m.SumStructureMana();
                a.Housing   += m.SumStructureHousing();   // Village capacity (occupancy denom + PopCap)
                a.People    += m.SettlePopulation;        // R3 — village-hex pop pool counts toward People
                                                          // (balances the Housing above so Villages help, not throttle)
            }
        }

        // Deactivate hungriest Keeps first until the realm is food-neutral (converges: keeps add 0 food).
        var order = new List<int>();
        for (int i = 0; i < keepUpk.Count; i++) order.Add(i);
        order.Sort((x, y) => keepUpk[y].CompareTo(keepUpk[x]));   // desc upkeep
        int activeUpkeep = capUpkeep;
        foreach (int i in order) activeUpkeep += keepUpk[i];
        int oi = 0;
        while (a.BaseFood < activeUpkeep && oi < order.Count)
        {
            activeUpkeep -= keepUpk[order[oi]];
            oi++;
        }
        a.Starving     = oi;
        a.ActiveUpkeep = activeUpkeep;
        a.ArmyCapBonus = capArmyCap;
        for (int k = 0; k < order.Count; k++)
        {
            bool starving = k < oi;                 // first oi in desc order are deactivated
            var tile = keepTiles[order[k]];
            if (!starving) a.ArmyCapBonus += keepCap[order[k]];
            if (mark) tile.SettleStarving = starving;
        }
        return a;
    }

    /// <summary>One economy step. See docs/P1_DESIGN_economy.md §2 (+ audit B1/B2/M3).</summary>
    void Tick()
    {
        var a = AggregateRealm(mark: true);
        StarvingKeeps = a.Starving;

        // occupancy (guard housing<=0 — no div-by-zero)
        float occupancy = (a.Housing <= 0) ? 0f : Mathf.Clamp01(People / (float)a.Housing);

        // production (round-half-up). Wood has no source in R0 (extractors restore it in R3).
        Food  += RoundUp(a.BaseFood  * occupancy);
        Gold  += RoundUp(a.BaseGold  * occupancy);
        Stone += RoundUp(a.BaseStone * occupancy);   // Mine stone (settlement income)

        // R4 — army upkeep: sum Food + Gold over all living units in every army.
        int armyFood = 0, armyGold = 0;
        for (int ai = 0; ai < _armies.Length; ai++)
        {
            var ar = _armies[ai]; if (ar == null) continue;
            foreach (var u in ar.Units)
            {
                if (!u.IsAlive) continue;
                armyFood += Mathf.RoundToInt(u.UpkeepFood);
                armyGold += Mathf.RoundToInt(u.UpkeepGold);
            }
        }
        Gold = Mathf.Max(0, Gold - armyGold);   // R4 — gold upkeep (elites/machines/mages)

        // upkeep (floor — player-friendly), scaled by same occupancy; + flat army food upkeep
        int payF = Mathf.FloorToInt(a.ActiveUpkeep * occupancy) + armyFood;
        int foodDeficit = Mathf.Max(0, payF - Food);
        Food = Mathf.Max(0, Food - payF);

        // population growth / decay — PER-SETTLEMENT (R1). Each built settlement grows toward
        // its OWN tier Housing cap using the same curve; the realm-level food deficit (from the
        // occupancy-scaled upkeep above) drives emigration across every pool. People is the sum.
        PopCap = a.Housing;
        People = GrowSettlements(foodDeficit > 0);

        ArmyCap = ARMY_CAP_BASE + a.ArmyCapBonus;

        Mana += a.BaseMana;   // R2 — Shrine/Library mana is flat (not pop-driven), applied pre-clamp

        // R3 — plot-extractor yields are FLAT (NOT occupancy-scaled): they're worked by realm labor,
        // not a local pop pool. Wood's ONLY source is the Lumberyard (FlatWood). Applied pre-clamp.
        Food  += a.FlatFood;
        Wood  += a.FlatWood;
        Stone += a.FlatStone;
        Mana  += a.FlatMana;

        Food = Mathf.Max(0, Food); Wood = Mathf.Max(0, Wood);
        Stone = Mathf.Max(0, Stone); Gold = Mathf.Max(0, Gold); Mana = Mathf.Max(0, Mana);

        MagePop = TotalPopulation / 100;   // R4 — mage-pop pool floor(totalPop/100) [R4 fix: total incl soldiers]

        HealStationedArmies();    // R4 — heal idle armies parked on owned built settlements

        OnResourcesChanged?.Invoke(Food, Wood, Stone, Gold, Mana);
        OnPopulationChanged?.Invoke(People, PopCap, ArmyCap);
    }

    /// <summary>R4 — each idle army parked on an owned BUILT settlement heals +12%/tick (+8% with an
    /// Apothecary built on that hex), capped at MaxHP.</summary>
    void HealStationedArmies()
    {
        for (int i = 0; i < _armies.Length; i++)
        {
            var army = _armies[i];
            if (army == null || army.IsBusy || !army.IsAlive) continue;
            var tile = army.CurrentTile;
            if (tile == null || !tile.IsOwned || tile.SettleState != SlotState.Built) continue;

            float rate = 0.12f;
            var apoth = tile.GetBuilding(BuildingKind.Apothecary);
            if (apoth != null && apoth.State == SlotState.Built) rate += 0.08f;

            foreach (var u in army.Units)
            {
                if (!u.IsAlive) continue;
                u.CurrentHP = Mathf.Min(u.MaxHP, u.CurrentHP + u.MaxHP * rate);
            }
        }
    }

    /// <summary>
    /// R1 — advances every owned built settlement's OWN population pool by one step toward its
    /// tier Housing cap (same curve as the old global block), then returns the new kingdom sum.
    /// <paramref name="foodDeficit"/> is the realm-level signal from the upkeep math (unchanged):
    /// when true, every pool emigrates instead of growing. The Capital keeps a MIN_CORE_POP floor.
    /// </summary>
    int GrowSettlements(bool foodDeficit)
    {
        int total = 0;
        foreach (var grp in _grid.AllGroups())
        {
            if (!grp.IsOwned) continue;
            foreach (var m in grp.Members)
            {
                // Each pool's cap: a built SETTLEMENT grows toward its tier Housing + building
                // Housing; a non-settlement VILLAGE hex (R3) grows toward its Σ Village Housing.
                // (A hex is one or the other — settling on a developed hex is blocked.) This lets
                // population actually GROW INTO Village/building housing instead of just inflating
                // the occupancy denominator (the bug that made extra housing reduce income).
                int cap;
                bool isCapital = false;
                if (m.SettleState == SlotState.Built)
                {
                    cap = Settlements.Get(m.Settle, m.SettleTier).Housing + m.SumBuildingHousing();
                    isCapital = m.Settle == SettleKind.Capital;
                }
                else if (m.SumStructureHousing() > 0)   // R3 — village hex (flat pop-limit increase)
                {
                    cap = m.SumStructureHousing();
                }
                else continue;   // not a pop-bearing hex

                int pop = m.SettlePopulation;
                if (cap <= 0)            pop = 0;
                else if (foodDeficit)    pop -= Mathf.CeilToInt(pop * EMIGRATE);
                else if (pop < cap)      pop  = Mathf.Min(cap, pop + Mathf.Max(1, Mathf.FloorToInt(pop * GROWTH)));
                if (isCapital) pop = Mathf.Max(MIN_CORE_POP, pop);
                pop = Mathf.Max(0, pop);
                m.SetSettlePopulation(pop);
                total += pop;
            }
        }
        return total;
    }

    /// <summary>Recomputes PopCap/ArmyCap immediately (after found/build/abandon), B1 pass included.
    /// People is re-derived as the Σ of per-settlement pools (capital floor applied first).</summary>
    void RecomputePopulation()
    {
        // Capital keeps its MIN_CORE_POP floor even outside the tick (e.g. right after founding).
        if (CapitalFounded && CastleTile != null && CastleTile.SettleState == SlotState.Built)
            CastleTile.SetSettlePopulation(Mathf.Max(CastleTile.SettlePopulation, MIN_CORE_POP));

        var a = AggregateRealm(mark: true);   // a.People sums the per-settlement pools (post-floor)
        StarvingKeeps = a.Starving;
        PopCap  = a.Housing;
        ArmyCap = ARMY_CAP_BASE + a.ArmyCapBonus;
        People  = a.People;
        MagePop = TotalPopulation / 100;   // R4 — keep mage-pop in sync (total incl soldiers)
        OnPopulationChanged?.Invoke(People, PopCap, ArmyCap);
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
