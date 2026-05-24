using UnityEngine;
using System;
using System.Collections;
using System.Collections.Generic;

/// <summary>
/// Central state machine.  Supports two fully independent armies (Army 0 = blue, Army 1 = orange).
/// The "active" army is the one that receives orders from the territory popup.
/// Both armies may move / harvest / occupy simultaneously.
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

    // ── Per-army state ────────────────────────────────────────────────────────
    public class ArmyData
    {
        public HexTile       CurrentTile;
        public bool          IsBusy;
        public readonly int  Index;
        public List<UnitData> Units = new List<UnitData>();
        public bool IsAlive => Units.Exists(u => u.IsAlive);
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

    // ── Gameplay gate ─────────────────────────────────────────────────────────
    public bool GameplayEnabled { get; private set; }

    // ── Wall ──────────────────────────────────────────────────────────────────
    public enum WallState { NotBuilt, UnderConstruction, Built }
    public WallState CurrentWallState { get; private set; } = WallState.NotBuilt;

    // ── Events ────────────────────────────────────────────────────────────────
    public event Action<HexTile>        OnTileSelected;
    public event Action                 OnSelectionCleared;
    public event Action<int, int, int>  OnResourcesChanged;   // food, wood, stone
    public event Action<WallState, int> OnWallStateChanged;   // state, countdown secs
    public event Action<HexTile>        OnTerritoryOccupied;
    public event Action<int>            OnArmySelected;       // armyIndex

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
    }

    void Start()
    {
        // HexGrid.Awake (-60) already ran; continent + groups are ready.
        CastleTile = _grid.GetCenterTile();

        // Prefer working at group level; fall back to individual tile if ungrouped
        var castleGroup = _grid.GetCenterGroup();
        if (castleGroup != null)
        {
            castleGroup.SetOwned(true);
            castleGroup.SetCastle(true);
        }
        else
        {
            CastleTile.SetOwned(true);
            CastleTile.SetCastle(true);
        }

        // Initialise both armies
        _armies[0] = new ArmyData(0);
        _armies[1] = new ArmyData(1);

        _armies[0].Units = CreateDefaultArmy();
        _armies[1].Units = CreateDefaultArmy();

        _armies[0].CurrentTile = CastleTile;
        _mover.SpawnAt(0, CastleTile);

        // Army 1 starts at the nearest land neighbor of the castle
        HexTile army1Start = FindNearestLandNeighbor(CastleTile) ?? CastleTile;
        _armies[1].CurrentTile = army1Start;
        _mover.SpawnAt(1, army1Start);

        _grid.RefreshOwnershipBorder();

        // Select Army 0 by default (highlights its disc)
        SelectArmy(0);

        // Passive income ticks every 5 s for all owned territories
        StartCoroutine(PassiveIncomeCoroutine());

        // UIManager shows name popup; gameplay stays locked until SetPlayerName()
    }

    void Update()
    {
        if (!GameplayEnabled) return;
        if (!Input.GetMouseButtonDown(0)) return;
        if (UnityEngine.EventSystems.EventSystem.current != null &&
            UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject()) return;

        Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);
        if (!Physics.Raycast(ray, out RaycastHit hit, 2000f))
        {
            ClearSelection();
            return;
        }

        // ArmyClickHandler.OnMouseDown already called SelectArmy — don't clear selection
        if (hit.collider.GetComponent<ArmyClickHandler>() != null) return;

        // HexTile.OnMouseDown already called OnTileClicked — don't clear selection
        if (hit.collider.GetComponent<HexTile>() != null) return;
        // TerritoryGroup.OnMouseDown already called OnGroupClicked — don't clear selection
        if (hit.collider.GetComponent<TerritoryGroup>() != null) return;

        // Clicked empty ground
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
        // Lake tile → select the whole lake body
        if (tile.LakeBody != null) { OnLakeBodyClicked(tile.LakeBody); return; }
        // If the tile belongs to a group, delegate to group selection
        if (tile.Group != null) { OnGroupClicked(tile.Group); return; }
        if (SelectedTile == tile) return;

        ClearGroupSelection();
        if (SelectedTile != null) SelectedTile.SetSelected(false);
        SelectedTile = tile;
        tile.SetSelected(true);
        OnTileSelected?.Invoke(tile);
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
        if (SelectedGroup != null)
        {
            SelectedGroup.SetSelected(false);
            SelectedGroup = null;
        }
    }

    void ClearLakeSelection()
    {
        if (SelectedLake != null)
        {
            SelectedLake.SetSelected(false);
            SelectedLake = null;
        }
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

    // ── Action: Move Army ─────────────────────────────────────────────────────

    public void MoveArmy(HexTile destination)
    {
        var army = ActiveArmy;
        if (army.IsBusy || !GameplayEnabled) return;
        if (!destination.IsPassable) return;
        if (destination == army.CurrentTile) return;

        army.IsBusy = true;
        var path = HexPathfinder.FindPath(army.CurrentTile, destination, _grid);
        int idx = army.Index;
        _mover.MoveAlongPath(idx, path, () =>
        {
            army.CurrentTile = destination;
            army.IsBusy      = false;
        });
    }

    // ── Action: Harvest Resource ───────────────────────────────────────────────

    public void HarvestResource(HexTile resourceTile)
    {
        var army = ActiveArmy;
        if (army.IsBusy || !GameplayEnabled) return;
        if (resourceTile.Resource == ResourceType.Empty) return;

        army.IsBusy = true;
        int idx = army.Index;
        var path = HexPathfinder.FindPath(army.CurrentTile, resourceTile, _grid);
        _mover.MoveAlongPath(idx, path, () =>
        {
            army.CurrentTile = resourceTile;
            StartCoroutine(HarvestCoroutine(army, resourceTile));
        });
    }

    IEnumerator HarvestCoroutine(ArmyData army, HexTile tile)
    {
        int idx = army.Index;
        float remaining = 3f;
        while (remaining > 0f)
        {
            _mover.ShowAboveText(idx, $"Gathering: {Mathf.CeilToInt(remaining)}");
            remaining -= Time.deltaTime;
            yield return null;
        }
        _mover.HideAboveText(idx);
        _mover.ShowCarriedResource(idx, tile.Resource);

        var returnPath = HexPathfinder.FindPath(army.CurrentTile, CastleTile, _grid);
        _mover.MoveAlongPath(idx, returnPath, () =>
        {
            army.CurrentTile = CastleTile;
            _mover.HideCarriedResource(idx);

            int    val = tile.ResourceValue;
            string rw  = "";
            if      (tile.Resource == ResourceType.Wheat) { Food  += val; rw = $"+{val} Food";  }
            else if (tile.Resource == ResourceType.Tree)  { Wood  += val; rw = $"+{val} Wood";  }
            else if (tile.Resource == ResourceType.Rock)  { Stone += val; rw = $"+{val} Stone"; }

            OnResourcesChanged?.Invoke(Food, Wood, Stone);
            _mover.ShowFloatingReward(idx, rw);
            army.IsBusy = false;
        });
    }

    // ── Action: Battle + Conquer Territory ───────────────────────────────────

    public void BattleTerritory(TerritoryGroup group)
    {
        var army = ActiveArmy;
        if (army == null || army.IsBusy || !GameplayEnabled) return;
        if (!group.HasBeast) return;
        if (!army.IsAlive) return;
        if (!IsGroupAdjacentToOwnedTerritory(group)) return;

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

        // Only the territory the army is attacking FROM (not all owned land)
        var atkGroup = army.CurrentTile?.Group;
        if (atkGroup != null && atkGroup.IsOwned)
        {
            BattleContext.AttackerAllHexes = new List<HexTile>(atkGroup.Members);
        }
        else
        {
            // Fallback: nearest owned group to the target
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

        var bmGO = new GameObject("BattleManager");
        DontDestroyOnLoad(bmGO);
        var bm   = bmGO.AddComponent<BattleManager>();
        bm.Begin(
            won      => OnBattleComplete(army, group, won),
            onRetreat: () => OnBattleRetreat(army));
    }

    /// <summary>
    /// Finds which owned hexes touch the target group (attacker border) and which
    /// target hexes touch owned territory (defender border), then computes the
    /// normalised attack direction from attacker centroid to defender centroid.
    /// </summary>
    void ComputeBattleBorder(TerritoryGroup targetGroup)
    {
        // Collect all owned land hexes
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

        // Fallback: if no adjacency found use a few representative hexes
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

        BattleContext.DefenderAllHexes = new List<HexTile>(targetGroup.Members);

        // Attack direction: attacker centroid → defender centroid (XZ only)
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
        // Remove units that died; survivors keep their current HP for next battle
        army.Units.RemoveAll(u => !u.IsAlive);

        if (won)
        {
            group.SetBeastDefeated();
            OnTileSelected?.Invoke(SelectedTile ?? army.CurrentTile);
            StartCoroutine(ConquestCoroutine(army, group));
        }
        else
        {
            // Entire army eliminated — despawn sprite, free busy lock
            _mover.DespawnArmy(army.Index);
            army.IsBusy = false;
            // Refresh popup (territory stays neutral)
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
    }

    // ── Action: Occupy Territory ──────────────────────────────────────────────

    public void OccupyTerritory(HexTile target)
    {
        var army = ActiveArmy;
        if (army.IsBusy || !GameplayEnabled) return;
        if (!target.IsPassable) return;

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
        float remaining = 10f;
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
    }

    // ── Passive resource income ───────────────────────────────────────────────

    /// <summary>
    /// Every 5 seconds awards +1 of each resource type per owned resource tile.
    /// Runs from Start() through the entire session.
    /// </summary>
    IEnumerator PassiveIncomeCoroutine()
    {
        while (true)
        {
            yield return new WaitForSeconds(5f);
            if (!GameplayEnabled) continue;

            int food = 0, wood = 0, stone = 0;
            foreach (var grp in _grid.AllGroups())
            {
                if (!grp.IsOwned) continue;
                foreach (var m in grp.Members)
                {
                    if      (m.Resource == ResourceType.Wheat) food++;
                    else if (m.Resource == ResourceType.Tree)  wood++;
                    else if (m.Resource == ResourceType.Rock)  stone++;
                }
            }

            if (food > 0 || wood > 0 || stone > 0)
            {
                Food  += food;
                Wood  += wood;
                Stone += stone;
                OnResourcesChanged?.Invoke(Food, Wood, Stone);
            }
        }
    }

    // ── Wall construction ─────────────────────────────────────────────────────

    public bool CanBuildWall() => CurrentWallState == WallState.NotBuilt
                                  && Stone >= 10 && Wood >= 15;

    public void BuildWall()
    {
        if (!CanBuildWall() || !GameplayEnabled) return;

        Stone -= 10;
        Wood  -= 15;
        OnResourcesChanged?.Invoke(Food, Wood, Stone);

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
        CastleTile.ShowWall(true);
        OnWallStateChanged?.Invoke(CurrentWallState, 0);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    static List<UnitData> CreateDefaultArmy()
    {
        var list = new List<UnitData>();
        for (int i = 0; i < 6; i++) list.Add(new UnitData(UnitData.UnitType.Swordsman));
        for (int i = 0; i < 4; i++) list.Add(new UnitData(UnitData.UnitType.Archer));
        return list;
    }

    static HexTile FindNearestLandNeighbor(HexTile tile)
    {
        foreach (var nb in tile.Neighbors)
            if (nb.IsPassable) return nb;
        return null;
    }

    static void SetupCamera()
    {
        Camera cam = Camera.main ?? FindFirstObjectByType<Camera>();
        if (cam == null) return;

        // Isometric projection: 30° pitch, 45° yaw → continent reads as a diamond.
        // 50×50 hex grid at R=2.5 → ~216×188 WU map.
        // forward = (0.612, -0.5, 0.612); position = -forward * 207 → (-127, 103, -127).
        cam.transform.rotation = Quaternion.Euler(30f, 45f, 0f);
        cam.transform.position = new Vector3(-127f, 103f, -127f);
        cam.orthographic       = true;
        cam.orthographicSize   = 88f;   // full 216×188 WU map overview; scroll to zoom in
        cam.clearFlags         = CameraClearFlags.SolidColor;
        cam.backgroundColor    = new Color(0.03f, 0.08f, 0.26f);

        // Attach pan/zoom controller if not already present
        if (cam.GetComponent<CameraController>() == null)
            cam.gameObject.AddComponent<CameraController>();
    }
}
