using UnityEngine;
using UnityEngine.EventSystems;
using System.Collections.Generic;

public enum ResourceType    { Empty, Wheat, Tree, Rock }
public enum TerritoryType   { Land, Ocean, Lake, River }

// ── P2 biome model (data + visuals) ─────────────────────────────────────────
public enum BiomeType : byte { None = 0, Plains, Forest, Hills, Mountain, Desert, Tundra, Oasis }
public enum ShoreType : byte { None = 0, Sandy, Rocky, BlackSand }

/// <summary>R2 — one internal building inside a built settlement shell (see BuildingCatalog).
/// Lives in HexTile.Buildings; only meaningful while the shell SettleState == Built.</summary>
public class SettlementBuilding : IBuildingView
{
    public BuildingKind Kind;
    public int          Level;
    public SlotState    State;          // UnderConstruction → Built
    public float        TimeRemaining;  // construction countdown (seconds)

    // ── IBuildingView (render-free seam for RealmSim) ──
    BuildingKind IBuildingView.Kind  => Kind;
    int          IBuildingView.Level => Level;
    SlotState    IBuildingView.State => State;
}

/// <summary>R3 — one structure on an inner small-hex PLOT of an OWNED, passable, NON-settlement
/// large hex (see StructureCatalog). Lives in HexTile._slots[i]; cleared when ownership is lost.</summary>
public class SmallHexStructure
{
    public StructureKind Kind;
    public int           Level;
    public SlotState     State;          // UnderConstruction → Built
    public float         TimeRemaining;  // construction countdown (seconds)
    public float         BuildDuration;  // R3 — total seconds of the in-flight build (for progress bars)
    public bool          IsUpgrading;    // R3 — true while an UPGRADE (not initial build) is in flight
}

/// <summary>
/// One Voronoi territory.  Stores territory state and all its visuals.
/// SetType() (re-)builds the face mesh so the tile can be reclassified after construction.
/// </summary>
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider))]
public class HexTile : MonoBehaviour, IRealmTile
{
    // ── IRealmTile (render-free seam for RealmSim) — return-type-adapting members.
    // Everything else (Settle, SettleTier, SettleState, HasSettlement, SettlePopulation,
    // SetSettlePopulation, SettleStarving, IsOwned, BuildingCount, BuiltStructureCount,
    // SumStructure*, SumBuildingHousing) already satisfies the interface implicitly.
    IReadOnlyList<IBuildingView> IRealmTile.Buildings => Buildings;
    IBuildingView IRealmTile.GetBuilding(BuildingKind kind) => GetBuilding(kind);

    // ── Public state ──────────────────────────────────────────────────────────
    public int           Index         { get; private set; }
    public List<HexTile> Neighbors     { get; private set; } = new List<HexTile>();

    // Classification
    public TerritoryType Type          { get; private set; } = TerritoryType.Land;
    public bool          IsFord        { get; private set; }
    public bool          IsPassable    => (Type == TerritoryType.Land || IsFord) && !IsWall;

    // ── P2 biome / terrain state (set by HexGrid during world-gen) ───────────────
    public BiomeType Biome         { get; private set; } = BiomeType.None;
    public ShoreType Shore         { get; private set; } = ShoreType.None;
    public float     Elevation     { get; private set; }
    public float     Moisture      { get; private set; }
    public float     Temperature   { get; private set; }
    public bool      IsMountain    { get; private set; }
    public bool      IsWall        { get; private set; }
    public bool      Snow          { get; private set; }
    public int       ChainDepth    { get; private set; }
    public float     MountainHeight { get; private set; }

    /// <summary>Deterministic per-hex seed (position-based) — picks the biome variant
    /// and per-hex UV flip so the map never visibly stamps the same tile twice.</summary>
    public uint      HexSeed       { get; private set; }

    // Territory group (set by HexGrid after grouping pass)
    public int           GroupIndex    { get; private set; } = -1;
    public TerritoryGroup Group        { get; private set; }

    // Lake body (set by HexGrid after lake-body formation pass)
    public LakeBody      LakeBody      { get; private set; }

    // Territory data
    public bool         IsOwned        { get; private set; }
    public bool         HasCastle      { get; private set; }
    public bool         HasBeast       { get; private set; }
    public ResourceType Resource       { get; private set; } = ResourceType.Empty;
    public int          ResourceValue  { get; private set; }

    // ── Inner-hex geometry (kept as pure art layout after districts were dropped) ─
    // A large hex subdivides into 7 inner small hexes (centre + 6 ring); the
    // settlement art packs buildings onto these via the fill order [0,1,4,2,5,3,6].
    public const int SLOT_COUNT = 7;

    // ── Settlement (P1 — Town / Keep / Capital tree, occupies the whole large hex) ─
    // Replaces the old per-slot district + whole-hex building model entirely.
    public SettleKind Settle          { get; private set; } = SettleKind.None;
    public int        SettleTier      { get; private set; }            // 1..5 when built/building
    public SlotState  SettleState     { get; private set; } = SlotState.Empty;
    public float      SettleTimeRemaining;
    public SettleKind SettleUpgradeTo { get; private set; } = SettleKind.None; // tier being built toward
    private GameObject _settleVisual;

    /// <summary>Set by the economy tick: a Keep the realm currently can't feed → contributes
    /// no upkeep, no army cap, AND no battle defence until food recovers (economy audit B1).</summary>
    public bool SettleStarving { get; set; }

    /// <summary>R1 — this settlement's OWN population pool. The kingdom total
    /// (GameManager.People) is the SUM of this over all owned built settlements; each
    /// settlement grows toward its tier Housing cap independently. 0 when empty/unbuilt.</summary>
    public int SettlePopulation { get; private set; }

    /// <summary>Sets this settlement's population (clamped ≥ 0). Driven by the economy tick.</summary>
    public void SetSettlePopulation(int v) => SettlePopulation = Mathf.Max(0, v);

    /// <summary>R2 — internal buildings layered on the built shell (one per kind, upgradable).
    /// Lazy-allocated; only meaningful while SettleState == Built; dropped in ClearSettlement.</summary>
    private List<SettlementBuilding> _buildings;
    public List<SettlementBuilding> Buildings => _buildings ??= new List<SettlementBuilding>();

    /// <summary>The building of <paramref name="kind"/> if present (built or under construction), else null.</summary>
    public SettlementBuilding GetBuilding(BuildingKind kind)
    {
        if (_buildings == null) return null;
        for (int i = 0; i < _buildings.Count; i++)
            if (_buildings[i].Kind == kind) return _buildings[i];
        return null;
    }

    /// <summary>Count of buildings (built + under-construction) — gated against BuildingSlotCap.</summary>
    public int BuildingCount => _buildings?.Count ?? 0;

    /// <summary>feature 4: the settlement building-slot cap is REMOVED — a settlement may hold any
    /// number of buildings. Kept as a symbol (UIManager reads it) but now effectively unlimited;
    /// enforcement was dropped in GameManager.CanBuildBuilding.</summary>
    public int BuildingSlotCap => int.MaxValue;

    /// <summary>Σ DefenceBonus of BUILT buildings here. Caller skips starving hexes (B1).</summary>
    public float SumBuildingDefence()
    {
        if (_buildings == null) return 0f;
        float def = 0f;
        for (int i = 0; i < _buildings.Count; i++)
        {
            var b = _buildings[i];
            if (b.State != SlotState.Built) continue;
            def += BuildingCatalog.Get(b.Kind, b.Level).DefenceBonus;
        }
        return def;
    }

    /// <summary>R2 — Σ HousingBonus of BUILT buildings here. Added to this settlement's own
    /// population cap so pop can actually grow into building-provided housing (audit fix: without
    /// this, Housing buildings only enlarged the occupancy denominator → lowered income).</summary>
    public int SumBuildingHousing()
    {
        if (_buildings == null) return 0;
        int h = 0;
        for (int i = 0; i < _buildings.Count; i++)
        {
            var b = _buildings[i];
            if (b.State != SlotState.Built) continue;
            h += BuildingCatalog.Get(b.Kind, b.Level).HousingBonus;
        }
        return h;
    }

    /// <summary>True once a whole-hex settlement/capital is fully built (used by click parking).</summary>
    public bool WholeHexBuilt => SettleState == SlotState.Built;
    /// <summary>True if a settlement is built or under construction here.</summary>
    public bool HasSettlement => Settle != SettleKind.None && SettleState != SlotState.Empty;

    // ── R3 — inner small-hex PLOT structures (extractors / villages) ─────────────
    /// <summary>One structure per inner small-hex plot (SLOT_COUNT). Lazy-allocated; only
    /// meaningful on an owned, passable, non-settlement hex; dropped via ClearSlots on loss.</summary>
    private SmallHexStructure[] _slots;

    /// <summary>The structure on plot <paramref name="i"/> (built or under construction), else null.</summary>
    public SmallHexStructure GetSlot(int i)
    {
        if (_slots == null || i < 0 || i >= SLOT_COUNT) return null;
        return _slots[i];
    }

    /// <summary>Sets plot <paramref name="i"/>'s structure (lazy-allocates the array).</summary>
    public void SetSlot(int i, SmallHexStructure s)
    {
        if (i < 0 || i >= SLOT_COUNT) return;
        _slots ??= new SmallHexStructure[SLOT_COUNT];
        _slots[i] = s;
    }

    /// <summary>Plots are valid (buildable) only on an owned, passable, non-settlement hex.</summary>
    public bool PlotsAvailable => IsOwned && IsPassable && !HasSettlement;

    /// <summary>Count of plot structures (built + under-construction).</summary>
    public int BuiltStructureCount   // built only (under-construction excluded)
    {
        get
        {
            if (_slots == null) return 0;
            int n = 0;
            for (int i = 0; i < _slots.Length; i++)
                if (_slots[i] != null && _slots[i].State == SlotState.Built) n++;
            return n;
        }
    }

    /// <summary>R3 — true if ANY plot holds a structure (built OR under construction). Used to block
    /// founding a settlement on an already-developed hex (a hex is plots XOR settlement).</summary>
    public bool HasAnyPlotStructure
    {
        get
        {
            if (_slots == null) return false;
            for (int i = 0; i < _slots.Length; i++)
                if (_slots[i] != null && _slots[i].State != SlotState.Empty) return true;
            return false;
        }
    }

    /// <summary>Σ FoodPerTick of BUILT plot structures (FLAT — not occupancy-scaled).</summary>
    public int SumStructureFood()  => SumStructure(0);
    /// <summary>Σ WoodPerTick of BUILT plot structures (Lumberyard — Wood's only source).</summary>
    public int SumStructureWood()  => SumStructure(1);
    /// <summary>Σ StonePerTick of BUILT plot structures.</summary>
    public int SumStructureStone() => SumStructure(2);
    /// <summary>Σ ManaPerTick of BUILT plot structures.</summary>
    public int SumStructureMana()  => SumStructure(3);
    /// <summary>Σ HousingBonus of BUILT plot structures (Village → realm PopCap).</summary>
    public int SumStructureHousing() => SumStructure(4);

    int SumStructure(int which)
    {
        if (_slots == null) return 0;
        int sum = 0;
        for (int i = 0; i < _slots.Length; i++)
        {
            var s = _slots[i];
            if (s == null || s.State != SlotState.Built) continue;
            var d = StructureCatalog.Get(s.Kind, s.Level);
            sum += which switch
            {
                0 => d.FoodPerTick,
                1 => d.WoodPerTick,
                2 => d.StonePerTick,
                3 => d.ManaPerTick,
                _ => d.HousingBonus,
            };
        }
        return sum;
    }

    /// <summary>Drops all plot structures (called on ownership loss; see ClearAllSlots). Also drops
    /// the village population pool, but only on a non-settlement hex (a settlement owns its own pool).</summary>
    public void ClearSlots()
    {
        _slots = null;
        if (Settle == SettleKind.None) SetSettlePopulation(0);   // R3 — clear village-hex pop pool
    }

    // Map-space site (0…mapW, 0…mapH) used for continent noise
    public Vector2 MapSite { get; private set; }

    /// <summary>Polygon vertices in world XZ space (Y = 0).</summary>
    public Vector3[] WorldPoly { get; private set; }

    // Hex grid coordinates (set by InitHex)
    public int HexCol { get; private set; }
    public int HexRow { get; private set; }

    // Legacy aliases
    public int Q => Index;
    public int R => 0;

    // ── Private ───────────────────────────────────────────────────────────────
    private Vector3[] _localPoly;    // stored for SetType rebuilds

    private MeshRenderer _faceRenderer;
    private Material     _faceMat;
    private GameObject   _faceGO;

    private static Material s_darkBorder;

    private GameObject   _sideGO;

    private LineRenderer _selectionLine;
    private LineRenderer _wallLine;
    private GameObject   _resourceIconGO;
    private GameObject   _beastVisualGO;
    private Color        _currentTint = Color.white;

    // ── STEP B — elevation as GEOMETRY (Y is PURELY VISUAL; pathfinding is graph-based) ──
    /// <summary>World-space Y of this tile's flat top surface, derived from elevation band
    /// (and mountain height). EVERY overlay/line/child re-anchors to this so raised tiles
    /// keep their selection rim, owner rim, borders, settlements etc. glued to the top.
    /// Set in SetBiome / SetMountain; defaults to the flat baseline pre-biome.</summary>
    public float TopY { get; private set; } = FACE_Y;

    /// <summary>Baseline (sea-level) face top Y — used by group/grid code as a TopY fallback.</summary>
    public const float FACE_BASELINE = 0.05f;
    private const float STEP = 0.7f;                           // quantized plateau height per band

    /// <summary>Quantized stepped-plateau top from the elevation band (0.05 / 0.75 / 1.45).</summary>
    float ComputeBaseTopY() => FACE_Y + ElevBand(Elevation) * STEP;

    /// <summary>Tall mountain top: 2 full steps + a height-scaled peak (~2.08 … 2.99 wu).</summary>
    float ComputeMountainTopY() =>
        FACE_Y + 2f * STEP + (0.9f + 1.3f * Mathf.Clamp01(MountainHeight - 0.8f)) * STEP;

    /// <summary>The face-top style for a biome (the silhouette "it's 3D" tell).</summary>
    static TopStyle StyleFor(BiomeType b) =>
        b == BiomeType.Mountain ? TopStyle.MountainCap :
        b == BiomeType.Hills    ? TopStyle.Domed :
                                  TopStyle.Beveled;

    /// <summary>Lowest top of any neighbour (passable preferred) — the floor a cliff drops to.</summary>
    float LowestNeighborTopY()
    {
        float lowest = float.MaxValue;
        bool passableFound = false, anyFound = false;
        float lowestAny = float.MaxValue;
        if (Neighbors != null)
            foreach (var nb in Neighbors)
            {
                if (nb == null) continue;
                anyFound = true;
                if (nb.TopY < lowestAny) lowestAny = nb.TopY;
                if (nb.IsPassable) { passableFound = true; if (nb.TopY < lowest) lowest = nb.TopY; }
            }
        if (passableFound) return lowest;
        if (anyFound)      return lowestAny;
        return FACE_Y - 0.1f;
    }

    // Mountain cap ring heights (jagged silhouette) — reused to extrude matching sides (no gap).
    private float[] _capRingY;

    // ── P2 biome face rendering ──────────────────────────────────────────────────
    private const float  FACE_Y       = 0.05f;                 // baseline face top Y
    private int          _variant;                             // HexSeed & 3
    private Material      _faceShared;                          // current shared biome/transition material
    private Color         _cliffColor   = new Color(0.40f, 0.50f, 0.30f); // side-wall colour (biome representative)
    private Color         _ownerColor   = new Color(1f, 0.86f, 0.32f);    // owner accent (inner rim)
    private LineRenderer  _ownerRim;
    // Owner rim made bold + opaque so player ownership reads at strategic (minified) zoom.
    private const float   OWNER_RIM_WIDTH = 0.18f;
    private const float   OWNER_RIM_ALPHA = 0.85f;

    // Cached face descriptor so SetOwned() can swap bright/dim materials without re-deriving.
    private BiomeType    _faceBiome   = BiomeType.None;
    private int          _faceBand;
    private bool         _faceSnow;
    private BiomeType    _faceTransTo = BiomeType.None;         // None = no edge transition
    private bool         _faceIsBiome;                          // true once SetBiome/SetMountain ran

    // AUDIT M2 — shared terrain face materials, keyed (biome, variant[+snow][+owned], elevation band).
    // Every tile of the same biome+variant+band+ownership shares one Material → static-batchable.
    // Ownership (M6) is folded into the material (not a MaterialPropertyBlock) so batching is
    // preserved: owned = full band brightness, unowned = darkened.
    private static readonly Dictionary<(BiomeType, int, int), Material> s_biomeMats =
        new Dictionary<(BiomeType, int, int), Material>();
    // AUDIT M4 — shared land↔land transition materials, keyed (biomeA, biomeB, band[+owned]).
    private static readonly Dictionary<(BiomeType, BiomeType, int), Material> s_transMats =
        new Dictionary<(BiomeType, BiomeType, int), Material>();

    private static readonly Color[] TerrainPalette =
    {
        new Color(0.42f, 0.66f, 0.34f),
        new Color(0.54f, 0.69f, 0.38f),
        new Color(0.36f, 0.58f, 0.28f),
        new Color(0.65f, 0.72f, 0.44f),
        new Color(0.68f, 0.63f, 0.42f),
        new Color(0.52f, 0.57f, 0.52f),
        new Color(0.45f, 0.52f, 0.60f),
        new Color(0.38f, 0.55f, 0.45f),
        new Color(0.70f, 0.55f, 0.35f),
        new Color(0.30f, 0.48f, 0.30f),
    };

    // ── Initialisation ────────────────────────────────────────────────────────

    /// <summary>
    /// Initialises a regular pointy-top hexagon tile.
    /// </summary>
    public void InitHex(int index, int col, int row, float radius, float mapW, float mapH)
    {
        Index  = index;
        HexCol = col;
        HexRow = row;

        // Position-based deterministic seed (visuals §2): same coord → same variant
        // across worlds (acceptable per audit M-f). Picks the biome texture variant.
        uint h = (uint)(col * 73856093) ^ (uint)(row * 19349663);
        h ^= h >> 13; h *= 2654435761u; h ^= h >> 16;
        HexSeed  = h;
        _variant = (int)(h & 3u);

        // MapSite in [0..mapW] × [0..mapH] for continent noise
        MapSite = new Vector2(
            transform.position.x + mapW * 0.5f,
            transform.position.z + mapH * 0.5f);

        if (s_darkBorder == null)
            // Darker + neutral (was greenish 0.06,0.09,0.06): the inter-hex grout reads as a
            // soft shadow seam, not a coloured grid line that fragments same-biome regions.
            s_darkBorder = MakeMat(new Color(0.04f, 0.045f, 0.05f));

        // Neutral grey until TerritoryGroup assigns a colour
        _currentTint = new Color(0.45f, 0.48f, 0.42f);
        _faceMat = MakeTexMat(HexTileArt.Grass(), _currentTint);

        // Pointy-top hexagon: vertex i is at angle (90 - i*60)°
        _localPoly = new Vector3[6];
        WorldPoly  = new Vector3[6];
        for (int i = 0; i < 6; i++)
        {
            float angle = (90f - i * 60f) * Mathf.Deg2Rad;
            float px = radius * Mathf.Cos(angle);
            float pz = radius * Mathf.Sin(angle);
            _localPoly[i] = new Vector3(px, 0f, pz);
            WorldPoly[i]  = transform.position + _localPoly[i];
        }

        // Border (full hex, Y=0 — dark grout / visual mesh)
        var borderMesh = BuildFanMesh(_localPoly, 0f);
        GetComponent<MeshFilter>().sharedMesh       = borderMesh;
        GetComponent<MeshRenderer>().sharedMaterial = s_darkBorder;
        // Collider uses a thin slab (Y = -0.05 … +0.15) so Physics.Raycast works
        // reliably — a perfectly flat mesh has zero Y-extent AABB, which PhysX rejects.
        GetComponent<MeshCollider>().sharedMesh     = BuildHitSlab(_localPoly);

        // Default face (land colours applied later by TerritoryGroup)
        RebuildFace(0.92f, 0.05f, false, _faceMat);
    }

    /// <summary>
    /// Updates the hex face colour without rebuilding any meshes.
    /// Called by TerritoryGroup to apply per-hex colour variation.
    /// Uses an Unlit/Color material so the territory colour shows regardless of scene lighting.
    /// </summary>
    public void SetTerritoryColor(Color color)
    {
        // AUDIT M6 — the green ownership tint is retired: the biome owns the face colour.
        // This is kept only for back-compat; the colour is stored as the owner accent
        // (used by the faint owner inner rim) and never multiplied into the biome texture.
        _currentTint = color;
        SetOwnerColor(color);
    }

    /// <summary>
    /// Hides the per-hex side extrusion so the parent TerritoryGroup's
    /// merged cliff takes visual priority.
    /// </summary>
    public void HideSideExtrusion()
    {
        if (_sideGO != null) _sideGO.SetActive(false);
    }

    /// <summary>
    /// Called when this hex joins a TerritoryGroup.
    /// Tints the dark border mesh to a slightly darker shade of the group colour
    /// (eliminates ugly black grout lines; the narrow gap between 96%-scale faces
    /// gives a subtle hint that individual hexes exist beneath the region).
    /// Also rebuilds the face at 96% scale to narrow that gap.
    /// MeshCollider is intentionally left enabled so clicks still register.
    /// </summary>
    private static Material s_greyLineMat;
    private LineRenderer    _groupSepLine;

    public void OnJoinGroup(Color groupColor)
    {
        // Full-size face (no rim); the grey separator is a LineRenderer of the SAME width
        // as the black territory outline, semi-transparent and consistent.
        // Preserve the biome material (set by SetBiome) — never fall back to the grey
        // pre-biome face, which would wipe out the biome colour.
        var mat = _faceShared != null ? _faceShared : _faceMat;
        // STEP B — rebuild the top at TopY with the biome's top style so grouped tiles keep
        // their geometry (the merged group cliff replaces the per-hex sides, which are hidden).
        float    top   = _faceIsBiome ? TopY : FACE_Y;
        TopStyle style = _faceIsBiome ? StyleFor(Biome) : TopStyle.Flat;
        RebuildFace(1.0f, top, false, mat, style);
        RebuildHitSlab();
        RefreshFaceMaterial();
        ShowGroupSeparator();
    }

    /// <summary>Semi-transparent grey outline around this large hex (same width as black lines).</summary>
    void ShowGroupSeparator()
    {
        if (WorldPoly == null || WorldPoly.Length < 3) return;
        if (s_greyLineMat == null)
        {
            s_greyLineMat = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color"));
            // Recede the per-hex grid: the separator is now a faint hint (alpha 0.20) so
            // same-biome/owned runs read as one region instead of a fragmented hex quilt.
            s_greyLineMat.color = new Color(0.50f, 0.50f, 0.55f, 0.20f);   // near-transparent grey
            s_greyLineMat.renderQueue = 3100;
        }
        if (_groupSepLine == null)
        {
            var go = new GameObject("GroupSep");
            go.transform.SetParent(transform, false);
            _groupSepLine = go.AddComponent<LineRenderer>();
            _groupSepLine.useWorldSpace   = true;
            _groupSepLine.loop            = true;
            _groupSepLine.widthMultiplier = LARGE_LINE_WIDTH;
            _groupSepLine.sortingOrder    = 2;          // under the black territory outline
            _groupSepLine.sharedMaterial  = s_greyLineMat;
        }
        int n = WorldPoly.Length;
        _groupSepLine.positionCount = n;
        for (int i = 0; i < n; i++)   // STEP B — anchored to the (possibly raised) tile top
            _groupSepLine.SetPosition(i, new Vector3(WorldPoly[i].x, TopY + 0.07f, WorldPoly[i].z));
    }

    /// <summary>Shared width for all large-hex boundary lines (grey / black / red / dashed).</summary>
    public const float LARGE_LINE_WIDTH = 0.12f;

    public void SetNeighbors(List<HexTile> nb) => Neighbors = nb;

    public void SetGroupIndex(int idx) { GroupIndex = idx; }
    public void SetGroup(TerritoryGroup g) { Group = g; }
    public void SetLakeBody(LakeBody lb)   { LakeBody = lb; }

    /// <summary>
    /// Styles this lake tile for membership in a LakeBody — seamless water surface
    /// with no dark grout between adjacent lake hexes.
    /// </summary>
    public void SetLakeBodyStyle()
    {
        var waterColor = MakeTexMat(HexTileArt.Lake(), new Color(0.22f, 0.60f, 0.88f));
        // Border mesh same colour as face → no visible dark grout
        GetComponent<MeshRenderer>().sharedMaterial = waterColor;
        // Full-size face covers the border area completely at Y=+0.02
        RebuildFace(1.0f, 0.02f, false, waterColor);
    }
    public void SetFord(bool ford)
    {
        IsFord = ford;
        if (Type == TerritoryType.River) SetType(TerritoryType.River); // rebuild visuals
    }

    /// <summary>
    /// Hides the individual tile face, border backdrop, and side extrusion so the
    /// TerritoryGroup visual takes over.  Keeps castle / resource / selection child
    /// GOs active.  Also disables the MeshCollider so only the group face catches clicks.
    /// </summary>
    public void SuppressVisuals()
    {
        GetComponent<MeshRenderer>().enabled = false;
        if (_faceGO  != null) _faceGO.SetActive(false);
        if (_sideGO  != null) _sideGO.SetActive(false);
        var col = GetComponent<MeshCollider>();
        if (col != null) col.enabled = false;
    }

    // ── Territory type ────────────────────────────────────────────────────────

    public void SetType(TerritoryType type)
    {
        Type = type;
        if (_sideGO != null) { Destroy(_sideGO); _sideGO = null; }

        switch (type)
        {
            case TerritoryType.Land:
                GetComponent<MeshRenderer>().sharedMaterial = s_darkBorder;
                // 92 % scale keeps crisp hex edges; no Chaikin (regular hexagons stay sharp)
                RebuildFace(0.92f, 0.05f, false, _faceMat);
                BuildSideExtrusion(_localPoly, 0f, -0.22f, _cliffColor);
                break;

            case TerritoryType.Ocean:
                // Seamless ocean: border and face share the same deep-blue colour
                GetComponent<MeshRenderer>().sharedMaterial = MakeMat(new Color(0.06f, 0.14f, 0.42f));
                RebuildFace(1.02f, -0.02f, false,
                    MakeTexMat(HexTileArt.Ocean(), new Color(0.09f, 0.20f, 0.52f)));
                if (_resourceIconGO != null) { Destroy(_resourceIconGO); _resourceIconGO = null; }
                break;

            case TerritoryType.Lake:
                GetComponent<MeshRenderer>().sharedMaterial = MakeMat(new Color(0.08f, 0.25f, 0.55f));
                RebuildFace(0.92f, 0.02f, false,
                    MakeTexMat(HexTileArt.Lake(), new Color(0.22f, 0.60f, 0.88f)));
                if (_resourceIconGO != null) { Destroy(_resourceIconGO); _resourceIconGO = null; }
                break;

            case TerritoryType.River:
                // Narrow impassable water channel — same blue as lake but slightly lighter.
                // Ford tiles (IsFord = true) are marked with a sandy tint.
                GetComponent<MeshRenderer>().sharedMaterial = MakeMat(IsFord
                    ? new Color(0.58f, 0.52f, 0.32f)
                    : new Color(0.06f, 0.20f, 0.50f));
                RebuildFace(0.94f, 0.01f, false, IsFord
                    ? MakeTexMat(HexTileArt.Grass(),  new Color(0.72f, 0.66f, 0.44f))
                    : MakeTexMat(HexTileArt.Lake(),   new Color(0.16f, 0.46f, 0.80f)));
                if (_resourceIconGO != null) { Destroy(_resourceIconGO); _resourceIconGO = null; }
                break;
        }
    }

    /// <summary>
    /// Recolours this ocean tile based on isometric depth.
    /// t=0 → far/NW edge (darkest), t=1 → near/SE edge (lightest).
    /// </summary>
    public void ApplyOceanDepth(float t)
    {
        var borderCol = Color.Lerp(new Color(0.03f, 0.07f, 0.24f), new Color(0.08f, 0.18f, 0.46f), t);
        var faceCol   = Color.Lerp(new Color(0.05f, 0.12f, 0.34f), new Color(0.12f, 0.26f, 0.60f), t);
        GetComponent<MeshRenderer>().sharedMaterial = MakeMat(borderCol);
        if (_faceRenderer != null)
            _faceRenderer.sharedMaterial = MakeTexMat(HexTileArt.Ocean(), faceCol);
    }

    // ── P2 biome / terrain visuals ──────────────────────────────────────────────

    /// <summary>Stores the per-tile noise fields (run FIRST, before SetBiome).</summary>
    public void SetNoise(float e, float m, float t)
    {
        Elevation   = Mathf.Clamp01(e);
        Moisture    = m;
        Temperature = t;
    }

    /// <summary>
    /// Applies the BASE biome look: full-colour biome texture (variant by HexSeed),
    /// 3-band elevation tint and elevation-scaled side extrusion. Does NOT dither edge
    /// transitions — that is deferred to <see cref="ApplyTransitions"/> (audit M4) so a tile
    /// next to a future Mountain isn't blended against a stale neighbour biome.
    /// </summary>
    public void SetBiome(BiomeType biome, float e, IReadOnlyList<BiomeType> neighborBiomes)
    {
        Biome     = biome;
        Elevation = Mathf.Clamp01(e);

        _faceBiome   = biome;
        _faceBand    = ElevBand(Elevation);
        _faceSnow    = false;
        _faceTransTo = BiomeType.None;
        _faceIsBiome = true;
        _cliffColor  = HexTileArt.BiomeColor(biome);

        // STEP B — elevation is GEOMETRY now: quantized stepped plateau top, biome-specific
        // top surface, and cliffs that drop the real height delta to the lowest neighbour.
        TopY = ComputeBaseTopY();
        _faceShared = CurrentFaceMaterial();
        RebuildFace(1.0f, TopY, false, _faceShared, StyleFor(biome));

        float bottomY = Mathf.Min(LowestNeighborTopY(), TopY - 0.1f);
        BuildSideExtrusion(_localPoly, TopY, bottomY, _cliffColor);
        RebuildHitSlab();
    }

    /// <summary>
    /// AUDIT M4 — final edge-blend pass, run after mountains + shores are finalised.
    /// Picks the dominant differing land-neighbour biome and swaps in a Bayer-dithered
    /// transition material (biomeA → biomeB over the outer rim). No extra geometry.
    /// (Deviation: blends radially toward the dominant neighbour rather than per-edge,
    /// because the neighbour-ordering of <paramref name="neighborBiomes"/> is not part of
    /// the contract — keeps the pass deterministic and batchable.)
    /// </summary>
    public void ApplyTransitions(IReadOnlyList<BiomeType> neighborBiomes)
    {
        if (Type != TerritoryType.Land || Biome == BiomeType.None || IsMountain) return;
        if (neighborBiomes == null) return;

        BiomeType best = BiomeType.None; int bestCount = 0;
        var counts = new Dictionary<BiomeType, int>();
        foreach (var nb in neighborBiomes)
        {
            if (nb == BiomeType.None || nb == Biome) continue;
            counts.TryGetValue(nb, out int c); c++; counts[nb] = c;
            if (c > bestCount) { bestCount = c; best = nb; }
        }
        if (best == BiomeType.None) return;

        _faceTransTo = best;
        _faceBand    = ElevBand(Elevation);
        _faceShared  = CurrentFaceMaterial();
        if (_faceRenderer != null) _faceRenderer.sharedMaterial = _faceShared;
    }

    /// <summary>
    /// Promotes this tile to a mountain: Mountain biome texture (snow variant when capped),
    /// raised face AND raised side-wall top together (audit M-e), taller cliff.
    /// </summary>
    public void SetMountain(bool wall, bool snow, int chainDepth, float height)
    {
        IsMountain    = true;
        IsWall        = wall;
        Snow          = snow;
        ChainDepth    = chainDepth;
        MountainHeight = height;
        Biome         = BiomeType.Mountain;

        _faceBiome   = BiomeType.Mountain;
        _faceBand    = 2;
        _faceSnow    = snow;
        _faceTransTo = BiomeType.None;
        _faceIsBiome = true;
        _cliffColor  = snow ? new Color(0.78f, 0.82f, 0.90f) : HexTileArt.BiomeColor(BiomeType.Mountain);

        // STEP B — a tall jagged cap (apex ~2-3wu). RebuildFace builds the cap and fills
        // _capRingY; the sides extrude from that SAME jagged rim down to the lowest neighbour,
        // so the cliff has no gap and reads the real height delta.
        TopY        = ComputeMountainTopY();
        _faceShared = CurrentFaceMaterial();
        RebuildFace(1.0f, TopY, false, _faceShared, TopStyle.MountainCap);

        float minRing = TopY;
        if (_capRingY != null)
            foreach (var ry in _capRingY) if (ry < minRing) minRing = ry;
        float bottomY = Mathf.Min(LowestNeighborTopY(), minRing - 0.2f);
        if (_capRingY != null && _capRingY.Length == _localPoly.Length)
            BuildSideExtrusion(_localPoly, _capRingY, bottomY, _cliffColor);
        else
            BuildSideExtrusion(_localPoly, TopY, bottomY, _cliffColor);
        RebuildHitSlab();

        ShowWall(wall);
    }

    /// <summary>Opens a mountain wall into a passable foothill — keeps IsMountain.</summary>
    public void ClearMountainWall()
    {
        IsWall = false;
        ShowWall(false);
    }

    /// <summary>Retextures this ocean tile as a coastal shore (stays Ocean / impassable).</summary>
    public void SetShore(ShoreType s)
    {
        Shore = s;
        Color tint;
        switch (s)
        {
            case ShoreType.Rocky:     tint = new Color(0.80f, 0.80f, 0.84f); break;
            case ShoreType.BlackSand: tint = new Color(0.74f, 0.74f, 0.80f); break;
            case ShoreType.Sandy:
            default:                  tint = new Color(0.96f, 0.93f, 0.86f); break;
        }
        if (_faceRenderer != null)
        {
            var m = MakeTexMat(HexTileArt.ForShore(s, _variant), tint);
            _faceShared = m;
            _faceRenderer.sharedMaterial = m;
        }
    }

    // ── Biome material / tint helpers ───────────────────────────────────────────

    static int ElevBand(float e) => e < 0.40f ? 0 : e < 0.70f ? 1 : 2;

    /// <summary>
    /// STEP A — _Color is now PURE WHITE. Under a real sun, VALUE belongs to the LIGHT, so the
    /// old elevation banding (0.80/1.00/1.20 — double-darkened against the toon shadow) and the
    /// ownership warm/dim (×1.06 / ×0.66 — stacked into mud/clipping) are BOTH removed. Elevation
    /// now lives in real GEOMETRY (TopY + beveled/domed/jagged tops); ownership readability lives
    /// in the owner-rim LineRenderer + red union/dashed borders. The texture renders at full
    /// vivid albedo, shaded only by the shader's colored-ambient-floor + sun ramp.
    /// </summary>
    static Color BandTint(int band, bool owned) => Color.white;

    /// <summary>
    /// AUDIT M2 — the shared cached terrain material for the tile's current face descriptor.
    /// Ownership is baked into the material (cache key) so there is NO MaterialPropertyBlock and
    /// batching is preserved. Material count ≈ biomes × variants × bands × {owned,neutral} — trivial.
    /// </summary>
    Material CurrentFaceMaterial()
    {
        // STEP A — ownership no longer touches _Color, so the cache key collapses to
        // (biome, variant, snow) — the old +100000 owned / +1000 neutral split is gone.
        // Fewer materials, batching preserved, identical bright albedo owned-or-not.
        if (_faceTransTo != BiomeType.None)
        {
            var tKey  = (_faceBiome, _faceTransTo, 0);
            if (s_transMats.TryGetValue(tKey, out var tm) && tm != null) return tm;
            tm = MakeTexMat(HexTileArt.ForTransition(_faceBiome, _faceTransTo), Color.white);
            s_transMats[tKey] = tm;
            return tm;
        }

        int vKey = _variant + (_faceSnow ? 1000 : 0);
        var key  = (_faceBiome, vKey, 0);
        if (s_biomeMats.TryGetValue(key, out var m) && m != null) return m;
        var tex = _faceSnow ? HexTileArt.Snow(_variant) : HexTileArt.ForBiome(_faceBiome, _variant);
        m = MakeTexMat(tex, Color.white);
        s_biomeMats[key] = m;
        return m;
    }

    /// <summary>Re-points the face renderer at the bright/dim shared material for the current
    /// ownership state (no mesh rebuild, no per-frame work).</summary>
    void RefreshFaceMaterial()
    {
        if (!_faceIsBiome || _faceRenderer == null) return;
        _faceShared = CurrentFaceMaterial();
        _faceRenderer.sharedMaterial = _faceShared;
    }

    /// <summary>Sets the owner-accent colour used by the faint inner rim on owned tiles.</summary>
    public void SetOwnerColor(Color c)
    {
        _ownerColor = c;
        if (_ownerRim != null && _ownerRim.sharedMaterial != null)
            _ownerRim.sharedMaterial.color = new Color(c.r, c.g, c.b, OWNER_RIM_ALPHA);
    }

    void ShowOwnerRim(bool show)
    {
        if (!show)
        {
            if (_ownerRim != null) _ownerRim.gameObject.SetActive(false);
            return;
        }
        if (WorldPoly == null || WorldPoly.Length < 3) return;
        if (_ownerRim == null)
        {
            var go = new GameObject("OwnerRim");
            go.transform.SetParent(transform, false);
            _ownerRim = go.AddComponent<LineRenderer>();
            _ownerRim.useWorldSpace   = true;
            _ownerRim.loop            = true;
            // Thicker owner rim (was 0.06 → invisible when minified): a bold player-coloured
            // border that survives strategic zoom, paired with the warm owned-region tint in
            // BandTint so ownership reads at wide zoom even when the rim shrinks to a few px.
            _ownerRim.widthMultiplier = OWNER_RIM_WIDTH;
            _ownerRim.sortingOrder    = 4;
            var mat = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color"));
            mat.color = new Color(_ownerColor.r, _ownerColor.g, _ownerColor.b, OWNER_RIM_ALPHA);
            mat.renderQueue = 3100;
            _ownerRim.sharedMaterial = mat;
        }
        int n = WorldPoly.Length;
        _ownerRim.positionCount = n;
        var ctr = transform.position;
        for (int i = 0; i < n; i++)
        {
            var p = Vector3.Lerp(WorldPoly[i], ctr, 0.12f);   // inset slightly from the edge
            _ownerRim.SetPosition(i, new Vector3(p.x, TopY + 0.10f, p.z));   // STEP B — ride the top
        }
        _ownerRim.gameObject.SetActive(true);
    }

    // ── State setters ─────────────────────────────────────────────────────────

    public void SetOwned(bool owned)
    {
        IsOwned = owned;
        // Rule (audit A2#6): losing a hex clears its buildings. Not reachable in current
        // PvE, but keeps slot/income/limit bookkeeping correct if territory loss is added.
        if (!owned) ClearAllSlots();

        // AUDIT M6 — readability without the green face tint: full colour + owner rim when
        // owned, darkened when neutral (bright/dim shared materials, swapped not tinted).
        RefreshFaceMaterial();
        ShowOwnerRim(owned);
    }

    // ── Inner-hex geometry (art layout only) ────────────────────────────────────

    /// <summary>Radius (centre→corner) of the large hex, derived from its polygon.</summary>
    public float BigRadius =>
        (WorldPoly != null && WorldPoly.Length > 0) ? (WorldPoly[0] - transform.position).magnitude : 2.5f;

    /// <summary>Radius of an inner small (build-plot) hex. Sized so the 7 sub-hexes touch
    /// (d = 2r) and fill the large hex rather than sitting as a tiny centre flower.</summary>
    public float SubHexRadius => BigRadius * 0.28f;

    /// <summary>
    /// Local-space centre of inner sub-hex <paramref name="slot"/> (0 = centre, 1-6 = ring
    /// toward the large hex's edge midpoints). 7 sub-hexes fill one large hex.
    /// </summary>
    public Vector3 SlotLocalPos(int slot, float y = 0.05f)
    {
        if (slot <= 0) return new Vector3(0f, y, 0f);            // centre sub-hex
        float ang = Mathf.Deg2Rad * (60f * (slot - 1));         // ring: 0,60,…,300
        float d   = BigRadius * 0.56f;                          // = 2 * SubHexRadius → sub-hexes touch
        return new Vector3(Mathf.Cos(ang) * d, y, Mathf.Sin(ang) * d);
    }

    public Vector3 SlotWorldPos(int slot, float y = 0.05f) => transform.position + SlotLocalPos(slot, y);

    // ── Settlement data model (Town / Keep / Capital) ───────────────────────────

    /// <summary>True if anything occupies this hex (settlement or capital).</summary>
    public bool HasAnyBuilding() => SettleState != SlotState.Empty;

    /// <summary>Begin building a NEW settlement (tier 1) or the founded Capital.</summary>
    public void SetSettlementConstruction(SettleKind kind, int tier, float seconds)
    {
        Settle              = kind;
        SettleTier          = Mathf.Clamp(tier, 1, Settlements.MAX_TIER);
        SettleUpgradeTo     = kind;
        SettleState         = SlotState.UnderConstruction;
        SettleTimeRemaining = seconds;
        SpawnSettlementVisual(construction: true);
    }

    /// <summary>Begin upgrading the existing settlement to the next tier (keeps current visual until done).</summary>
    public void SetSettlementUpgrading(int toTier, float seconds)
    {
        SettleState         = SlotState.UnderConstruction;
        SettleUpgradeTo     = Settle;
        SettleTimeRemaining = seconds;
        // Visual stays at the current built tier; a small scaffold FX marks the upgrade.
        if (_settleVisual != null && _settleVisual.GetComponent<BuildingConstructionFX>() == null)
            _settleVisual.AddComponent<BuildingConstructionFX>().InitSettlement(this);
    }

    /// <summary>Finish construction/upgrade: bump to the target tier and rebuild the final mesh.
    /// Legacy entry (SetCastle's instant path) — infers new vs upgrade from the current pool.</summary>
    public void SetSettlementBuilt(int finalTier) =>
        SetSettlementBuilt(finalTier, isNewSettlement: SettlePopulation <= 0);

    /// <summary>feature 7: seed StartPop ONLY for a brand-NEW settlement; a tier UPGRADE PRESERVES
    /// the current SettlePopulation. The new-vs-upgrade decision is now EXPLICIT (the old
    /// `SettlePopulation > 0` proxy could mis-fire and zero/reset a settlement's populace on
    /// upgrade — covers Capital, Town and Keep).</summary>
    public void SetSettlementBuilt(int finalTier, bool isNewSettlement)
    {
        if (Settle == SettleKind.None) { SettleState = SlotState.Empty; return; }
        SettleTier          = Mathf.Clamp(finalTier, 1, Settlements.MAX_TIER);
        SettleState         = SlotState.Built;
        SettleTimeRemaining = 0f;
        if (Settle == SettleKind.Capital) HasCastle = true;
        // R1/R4 — a freshly built settlement seeds its starting populace (R4 rescale: capital 10k,
        // town/keep 5k; grows toward the tier Housing cap). Upgrades keep their grown population.
        if (isNewSettlement) SettlePopulation = Settlements.StartPop(Settle);
        SpawnSettlementVisual(construction: false);
    }

    public void ClearSettlement()
    {
        if (_settleVisual != null) { Destroy(_settleVisual); _settleVisual = null; }
        Settle              = SettleKind.None;
        SettleTier          = 0;
        SettleState         = SlotState.Empty;
        SettleTimeRemaining = 0f;
        SettleUpgradeTo     = SettleKind.None;
        SettlePopulation    = 0;   // R1 — abandon/clear drops this settlement's pop pool
        _buildings?.Clear();       // R2 — losing the shell drops its internal buildings
    }

    public void ClearAllSlots() { ClearSettlement(); ClearSlots(); }   // R3 — also drop plot structures on loss

    void SpawnSettlementVisual(bool construction)
    {
        if (_settleVisual != null) { Destroy(_settleVisual); _settleVisual = null; }
        if (Settle == SettleKind.None || SettleTier < 1) return;
        var go = new GameObject("Settlement");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0f, TopY + 0.02f, 0f);   // STEP B — sit on the raised top
        go.transform.localScale    = Vector3.one * (BigRadius * 1.1f);   // unified scale (audit m1)
        // P2 settlement↔terrain: pass the hex biome + elevation so BuildingArt can clear trees
        // to footprint, terrace on hills, and biome-tint the developed ground plate.
        BuildingArt.BuildSettlement(Settle, SettleTier, go, Index, Biome, Elevation);
        if (construction) go.AddComponent<BuildingConstructionFX>().InitSettlement(this);
        _settleVisual = go;
    }

    public void SetCastle(bool hasCastle)
    {
        HasCastle = hasCastle;
        if (hasCastle)
        {
            // The capital is a Capital-kind settlement. If none exists yet (legacy/instant
            // path), instantiate tier 1 immediately; the found-capital flow uses the
            // construction path instead via SetSettlementConstruction(Capital, 1).
            if (Settle != SettleKind.Capital || SettleState != SlotState.Built)
            {
                Settle = SettleKind.Capital;
                SetSettlementBuilt(SettleTier < 1 ? 1 : SettleTier);
            }
        }
        else
        {
            if (Settle == SettleKind.Capital) ClearSettlement();
        }
    }

    public void SetResource(ResourceType t, int value)
    {
        Resource      = t;
        ResourceValue = value;
        if (_resourceIconGO != null) { Destroy(_resourceIconGO); _resourceIconGO = null; }
        if (t != ResourceType.Empty) BuildResourceIcon(t);
        // AUDIT — the biome owns the face texture now; resources no longer override
        // _MainTex (that path corrupted the colour). Only the icon prop telegraphs resource.
    }

    public void SetSelected(bool selected)
    {
        if (selected) ShowSelectionLine();
        else          HideSelectionLine();
    }

    public void ShowWall(bool show)
    {
        if (show && _wallLine == null)   BuildWallVisual();
        if (!show && _wallLine != null)  { Destroy(_wallLine.gameObject); _wallLine = null; }
    }

    public void SetBeast(bool hasBeast)
    {
        HasBeast = hasBeast;
        if (hasBeast)
        {
            if (_beastVisualGO == null) BuildBeastVisual();
        }
        else
        {
            if (_beastVisualGO != null) { Destroy(_beastVisualGO); _beastVisualGO = null; }
        }
    }

    public void SetHighlight(bool on) { } // legacy stub

    // ── Face mesh rebuild ─────────────────────────────────────────────────────

    // STEP B — the face top is no longer always a flat fan: land gets a beveled rim, hills a
    // raised dome, mountains a jagged cap. Flat is kept for water/ocean/pre-biome.
    enum TopStyle { Flat, Beveled, Domed, MountainCap }

    void RebuildFace(float scale, float yOff, bool smooth, Material mat, TopStyle style = TopStyle.Flat)
    {
        if (_faceGO != null) Destroy(_faceGO);
        _faceGO = new GameObject("Face");
        _faceGO.transform.SetParent(transform, false);

        var poly = ScalePoly(_localPoly, scale);
        if (smooth) poly = Chaikin(poly, 2);
        _faceGO.AddComponent<MeshFilter>().sharedMesh = BuildTopMesh(poly, yOff, style);
        _faceRenderer = _faceGO.AddComponent<MeshRenderer>();
        _faceRenderer.sharedMaterial = mat;
    }

    /// <summary>Rebuilds the click collider so its top reaches TopY+0.15 — raised tiles must
    /// still catch the downward ray from the iso camera (else clicks miss raised hexes).</summary>
    void RebuildHitSlab()
    {
        var col = GetComponent<MeshCollider>();
        if (col != null) col.sharedMesh = BuildHitSlab(_localPoly, -0.05f, TopY + 0.15f);
    }

    /// <summary>Dispatches to the right top-surface builder (fills _capRingY for mountains).</summary>
    Mesh BuildTopMesh(Vector3[] poly, float y, TopStyle style)
    {
        switch (style)
        {
            case TopStyle.Beveled:     return BuildBeveledTop(poly, y);
            case TopStyle.Domed:       return BuildDomedTop(poly, y);
            case TopStyle.MountainCap: return BuildMountainCap(poly, y);
            default:                   return BuildFanMesh(poly, y);
        }
    }

    // ── Visuals ───────────────────────────────────────────────────────────────

    void ShowSelectionLine()
    {
        if (_selectionLine == null)
        {
            var go = new GameObject("SelLine");
            go.transform.SetParent(transform, false);
            _selectionLine = go.AddComponent<LineRenderer>();
            _selectionLine.useWorldSpace   = true;
            _selectionLine.loop            = true;
            _selectionLine.widthMultiplier = 0.14f;
            _selectionLine.sortingOrder    = 5;
            var mat = MakeMat(new Color(1f, 0.88f, 0f));
            mat.renderQueue = 3100;
            _selectionLine.sharedMaterial  = mat;
            int N = WorldPoly.Length;
            _selectionLine.positionCount = N;
            for (int i = 0; i < N; i++)   // STEP B — anchored to the tile top
                _selectionLine.SetPosition(i, new Vector3(WorldPoly[i].x, TopY + 0.18f, WorldPoly[i].z));
        }
        _selectionLine.gameObject.SetActive(true);
    }

    void HideSelectionLine()
    {
        if (_selectionLine != null) _selectionLine.gameObject.SetActive(false);
    }

    void BuildResourceIcon(ResourceType type)
    {
        _resourceIconGO = new GameObject("ResIcon");
        _resourceIconGO.transform.SetParent(transform, false);
        _resourceIconGO.transform.localPosition = new Vector3(0f, TopY + 0.30f, 0f);   // STEP B — above the raised top

        Color col; PrimitiveType pt; Vector3 scale;
        switch (type)
        {
            case ResourceType.Wheat:
                col = new Color(1.0f, 0.85f, 0.10f); pt = PrimitiveType.Sphere;
                scale = new Vector3(0.28f, 0.14f, 0.28f); break;
            case ResourceType.Tree:
                col = new Color(0.12f, 0.52f, 0.12f); pt = PrimitiveType.Cylinder;
                scale = new Vector3(0.18f, 0.28f, 0.18f); break;
            default: // Rock
                col = new Color(0.55f, 0.55f, 0.58f); pt = PrimitiveType.Sphere;
                scale = new Vector3(0.24f, 0.20f, 0.24f); break;
        }
        AddPrim(_resourceIconGO, pt, Vector3.zero, scale, col);
    }

    // ── Army camp visuals (temporary tents + palisade; light mesh, audit M1) ────
    private GameObject _campGO;

    public void ShowCamp(int style)
    {
        HideCamp();
        _campGO = new GameObject("ArmyCamp");
        _campGO.transform.SetParent(transform, false);
        _campGO.transform.localPosition = new Vector3(0f, TopY + 0.02f, 0f);   // STEP B — sit on the raised top
        // Camps always use the light tents+palisade mesh (never a full Keep — audit M1).
        BuildTemporaryCamp(_campGO);
    }

    public void HideCamp() { if (_campGO != null) { Destroy(_campGO); _campGO = null; } }

    void BuildTemporaryCamp(GameObject p)
    {
        float r = BigRadius;
        var cloth = new Color(0.80f, 0.68f, 0.48f);
        var roof  = new Color(0.55f, 0.28f, 0.20f);
        AddPrim(p, PrimitiveType.Cylinder, new Vector3(0, 0.02f, 0),
                new Vector3(r*0.95f, 0.02f, r*0.95f), new Color(0.50f, 0.45f, 0.34f));
        Vector3[] spots = { new Vector3(-r*0.26f,0,-r*0.10f), new Vector3(r*0.24f,0,-r*0.18f), new Vector3(0,0,r*0.28f) };
        foreach (var o in spots)
        {
            AddPrim(p, PrimitiveType.Cube, o + new Vector3(0,r*0.12f,0), new Vector3(r*0.22f,r*0.18f,r*0.22f), cloth);
            AddPrim(p, PrimitiveType.Cube, o + new Vector3(0,r*0.26f,0), new Vector3(r*0.26f,r*0.08f,r*0.26f), roof);
        }
        AddPrim(p, PrimitiveType.Cylinder, new Vector3(0,r*0.04f,0), new Vector3(r*0.08f,r*0.04f,r*0.08f),
                new Color(0.20f,0.15f,0.10f));
        AddPrim(p, PrimitiveType.Sphere, new Vector3(0,r*0.10f,0), new Vector3(r*0.06f,r*0.08f,r*0.06f),
                new Color(1f,0.5f,0.12f));
        for (int i = 0; i < 6; i++)   // palisade posts
        {
            float a = Mathf.Deg2Rad * (60f*i);
            AddPrim(p, PrimitiveType.Cube, new Vector3(Mathf.Cos(a)*r*0.45f, r*0.10f, Mathf.Sin(a)*r*0.45f),
                    new Vector3(r*0.05f, r*0.22f, r*0.05f), new Color(0.45f,0.32f,0.18f));
        }
    }

    void BuildBeastVisual()
    {
        _beastVisualGO = new GameObject("Beast");
        _beastVisualGO.transform.SetParent(transform, false);
        _beastVisualGO.transform.localPosition = new Vector3(0f, TopY + 0.55f, 0f);   // STEP B — above the raised top
        var anim = _beastVisualGO.AddComponent<DirectionalSpriteAnimator>();
        anim.CharacterName = "Monster";
    }

    void BuildWallVisual()
    {
        var go = new GameObject("Wall");
        go.transform.SetParent(transform, false);
        _wallLine = go.AddComponent<LineRenderer>();
        _wallLine.useWorldSpace   = true;
        _wallLine.loop            = true;
        _wallLine.widthMultiplier = 0.20f;
        _wallLine.sortingOrder    = 2;
        _wallLine.sharedMaterial  = MakeMat(new Color(0.60f,0.57f,0.49f));
        int N = WorldPoly.Length;
        _wallLine.positionCount = N;
        for (int i = 0; i < N; i++)   // STEP B — anchored to the (tall) tile top
            _wallLine.SetPosition(i, new Vector3(WorldPoly[i].x, TopY + 0.38f, WorldPoly[i].z));
    }

    void AddPrim(GameObject parent, PrimitiveType t, Vector3 pos, Vector3 scale, Color col)
    {
        var go = GameObject.CreatePrimitive(t);
        go.transform.SetParent(parent.transform, false);
        go.transform.localPosition = pos;
        go.transform.localScale    = scale;
        Destroy(go.GetComponent<Collider>());
        go.GetComponent<Renderer>().sharedMaterial = MakeMat(col);
    }

    // ── Click ─────────────────────────────────────────────────────────────────

    void OnMouseDown()
    {
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
        GameManager.Instance?.OnTileClicked(this);
    }

    // ── Hover highlight (one shared outline, repositioned to the hovered hex) ────
    private static LineRenderer s_hoverLine;
    private static HexTile      s_hoverTile;

    void OnMouseEnter()
    {
        var gm = GameManager.Instance;
        if (gm == null || !gm.GameplayEnabled) return;
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
        gm.NotifyHexHover(this);                // show the hex name on top (all hexes)
        if (gm.IsManaging) return;
        if (gm.IsMoveArmed) gm.PreviewMovePath(this);   // show the route arrow to this hex
        if (!IsPassable && !IsOwned) return;    // highlight only clickable hexes
        ShowHoverOn(this);
    }

    void OnMouseExit()
    {
        HideHoverIf(this);
        if (GameManager.Instance != null) GameManager.Instance.NotifyHexHover(null);
    }

    static void ShowHoverOn(HexTile t)
    {
        if (t.WorldPoly == null || t.WorldPoly.Length < 3) return;
        if (s_hoverLine == null)
        {
            var go = new GameObject("HexHover");
            s_hoverLine = go.AddComponent<LineRenderer>();
            s_hoverLine.useWorldSpace   = true;
            s_hoverLine.loop            = true;
            s_hoverLine.widthMultiplier = 0.11f;
            s_hoverLine.sortingOrder    = 7;
            var mat = MakeMat(new Color(0.70f, 0.92f, 1f));   // soft cyan-white, distinct from yellow select
            mat.renderQueue = 3100;
            s_hoverLine.sharedMaterial = mat;
        }
        s_hoverTile = t;
        int n = t.WorldPoly.Length;
        s_hoverLine.positionCount = n;
        for (int i = 0; i < n; i++)   // STEP B — anchored to the hovered tile's top
            s_hoverLine.SetPosition(i, new Vector3(t.WorldPoly[i].x, t.TopY + 0.22f, t.WorldPoly[i].z));
        s_hoverLine.gameObject.SetActive(true);
    }

    static void HideHoverIf(HexTile t)
    {
        if (s_hoverTile == t && s_hoverLine != null)
        {
            s_hoverLine.gameObject.SetActive(false);
            s_hoverTile = null;
        }
    }

    // ── Side extrusion (isometric depth illusion) ────────────────────────────

    /// <summary>
    /// Builds quad-strip side walls from topY down to bottomY around <paramref name="poly"/>.
    /// Edges facing the iso-light direction (NW in world ≈ (-1,0,-1)) are shaded lighter;
    /// back-facing edges are darker — giving a two-tone left/right face.
    /// </summary>
    void BuildSideExtrusion(Vector3[] poly, float topY, float bottomY, Color cliffColor)
    {
        // STEP B — uniform-top convenience overload (flat plateaus).
        var tops = new float[poly.Length];
        for (int i = 0; i < poly.Length; i++) tops[i] = topY;
        BuildSideExtrusion(poly, tops, bottomY, cliffColor);
    }

    /// <summary>Per-vertex top heights — the mountain cap extrudes its jagged rim down with no gap.</summary>
    void BuildSideExtrusion(Vector3[] poly, float[] topYs, float bottomY, Color cliffColor)
    {
        if (_sideGO != null) Destroy(_sideGO);
        _sideGO = new GameObject("Sides");
        _sideGO.transform.SetParent(transform, false);

        int N = poly.Length;
        // Iso camera at Euler(30,45,0) looks from NE; light comes from upper-left (NW world).
        var litDir = new Vector3(-1f, 0f, -1f).normalized;

        var lightVerts = new List<Vector3>();
        var lightTris  = new List<int>();
        var darkVerts  = new List<Vector3>();
        var darkTris   = new List<int>();

        for (int i = 0; i < N; i++)
        {
            int j = (i + 1) % N;
            var A = new Vector3(poly[i].x, topYs[i], poly[i].z);
            var B = new Vector3(poly[j].x, topYs[j], poly[j].z);
            var C = new Vector3(poly[j].x, bottomY,  poly[j].z);
            var D = new Vector3(poly[i].x, bottomY,  poly[i].z);

            // Outward XZ normal for this edge (rotate edge direction 90° CW)
            var edgeDir = new Vector3(B.x - A.x, 0f, B.z - A.z).normalized;
            var norm    = new Vector3(edgeDir.z, 0f, -edgeDir.x);
            bool lit    = Vector3.Dot(norm, litDir) >= 0f;

            var vl = lit ? lightVerts : darkVerts;
            var tl = lit ? lightTris  : darkTris;
            int vi = vl.Count;
            vl.Add(A); vl.Add(B); vl.Add(C); vl.Add(D);
            tl.Add(vi); tl.Add(vi+1); tl.Add(vi+2);
            tl.Add(vi); tl.Add(vi+2); tl.Add(vi+3);
        }

        // AUDIT M3 — cliff colour comes from the biome representative colour, NOT _faceMat.color
        // (the face tint is now near-white, which would render grey cliffs).
        Color bc = cliffColor;
        SpawnSideGroup(lightVerts, lightTris, new Color(bc.r*0.56f, bc.g*0.56f, bc.b*0.56f));
        SpawnSideGroup(darkVerts,  darkTris,  new Color(bc.r*0.36f, bc.g*0.36f, bc.b*0.36f));
    }

    void SpawnSideGroup(List<Vector3> verts, List<int> tris, Color col)
    {
        if (verts.Count == 0) return;
        var go = new GameObject("SideGroup");
        go.transform.SetParent(_sideGO.transform, false);
        var mesh = new Mesh();
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = MakeMat(col);
    }

    // ── Mesh helpers ──────────────────────────────────────────────────────────

    static Mesh BuildFanMesh(Vector3[] poly, float y)
    {
        int N = poly.Length;
        if (N < 3) return new Mesh();
        var c = Vector3.zero;
        foreach (var v in poly) c += v;
        c = new Vector3(c.x / N, y, c.z / N);
        var verts = new Vector3[N + 1]; verts[0] = c;
        for (int i = 0; i < N; i++) verts[i+1] = new Vector3(poly[i].x, y, poly[i].z);
        var tris = new int[N * 3];
        // CW winding from above → normal points +Y → visible to camera looking down.
        for (int i = 0; i < N; i++)
        { tris[i*3]=0; tris[i*3+1]=i+1; tris[i*3+2]=(i+1)%N+1; }

        // UV coords: project XZ relative to centroid, normalised by bounding radius
        float maxR = 0.001f;
        float cx = c.x, cz = c.z;
        foreach (var v in poly) maxR = Mathf.Max(maxR, Mathf.Sqrt((v.x-cx)*(v.x-cx)+(v.z-cz)*(v.z-cz)));
        var uvs = new Vector2[N + 1];
        uvs[0] = new Vector2(0.5f, 0.5f);
        for (int i = 0; i < N; i++)
            uvs[i+1] = new Vector2((poly[i].x - cx) / (2f * maxR) + 0.5f,
                                   (poly[i].z - cz) / (2f * maxR) + 0.5f);

        var m = new Mesh(); m.vertices=verts; m.triangles=tris; m.uv=uvs;
        m.RecalculateNormals(); m.RecalculateBounds(); return m;
    }

    // ── STEP B — top-surface builders (give every land top real form under the sun) ──────

    /// <summary>UV for a top vertex: XZ projected about the centroid, normalised by radius
    /// (matches BuildFanMesh so the same albedo texture maps identically).</summary>
    static Vector2 TopUV(float x, float z, float cx, float cz, float maxR)
        => new Vector2((x - cx) / (2f * maxR) + 0.5f, (z - cz) / (2f * maxR) + 0.5f);

    /// <summary>
    /// Land top: a flat plateau at <paramref name="y"/> framed by a thin inset bevel RING whose
    /// rim drops ~0.06 — the rim's outward-tilted normal catches the sun and the dropped edge
    /// reads in silhouette. This bevel is the single biggest "it's 3D" tell for flat biomes.
    /// </summary>
    static Mesh BuildBeveledTop(Vector3[] poly, float y)
    {
        int N = poly.Length;
        if (N < 3) return new Mesh();
        const float INSET = 0.10f;   // ~1-2 texel inset toward centre
        const float DROP  = 0.06f;   // rim drop below the flat top

        Vector3 c = Vector3.zero; foreach (var v in poly) c += v; c /= N;
        float cx = c.x, cz = c.z, maxR = 0.001f;
        foreach (var v in poly) maxR = Mathf.Max(maxR, Mathf.Sqrt((v.x-cx)*(v.x-cx)+(v.z-cz)*(v.z-cz)));

        // verts: [0]=centre(top), [1..N]=inner ring(top), [N+1..2N]=outer ring(dropped)
        var verts = new Vector3[1 + 2*N];
        var uvs   = new Vector2[1 + 2*N];
        verts[0] = new Vector3(cx, y, cz);
        uvs[0]   = new Vector2(0.5f, 0.5f);
        for (int i = 0; i < N; i++)
        {
            var p = poly[i];
            var inner = new Vector3(cx + (p.x-cx)*(1f-INSET), y,        cz + (p.z-cz)*(1f-INSET));
            var outer = new Vector3(p.x,                      y - DROP, p.z);
            verts[1+i]     = inner;  uvs[1+i]     = TopUV(inner.x, inner.z, cx, cz, maxR);
            verts[1+N+i]   = outer;  uvs[1+N+i]   = TopUV(outer.x, outer.z, cx, cz, maxR);
        }

        var tris = new List<int>(N * 9);
        // flat top fan (centre → inner ring) — same winding as BuildFanMesh (+Y normal)
        for (int i = 0; i < N; i++) { tris.Add(0); tris.Add(1+i); tris.Add(1+(i+1)%N); }
        // bevel ring quads (inner top → outer dropped) — same winding as BuildSideExtrusion
        for (int i = 0; i < N; i++)
        {
            int i1 = (i+1)%N, ii = 1+i, ij = 1+i1, oi = 1+N+i, oj = 1+N+i1;
            tris.Add(ii); tris.Add(ij); tris.Add(oj);
            tris.Add(ii); tris.Add(oj); tris.Add(oi);
        }

        var m = new Mesh(); m.vertices = verts; m.uv = uvs; m.SetTriangles(tris, 0);
        m.RecalculateNormals(); m.RecalculateBounds(); return m;
    }

    /// <summary>Hills: a flat ring at <paramref name="y"/> with the centre vertex raised +0.25,
    /// so the fan tilts into a low lit dome.</summary>
    static Mesh BuildDomedTop(Vector3[] poly, float y)
    {
        int N = poly.Length;
        if (N < 3) return new Mesh();
        Vector3 c = Vector3.zero; foreach (var v in poly) c += v; c /= N;
        float cx = c.x, cz = c.z, maxR = 0.001f;
        foreach (var v in poly) maxR = Mathf.Max(maxR, Mathf.Sqrt((v.x-cx)*(v.x-cx)+(v.z-cz)*(v.z-cz)));

        var verts = new Vector3[N + 1];
        var uvs   = new Vector2[N + 1];
        verts[0] = new Vector3(cx, y + 0.25f, cz);  uvs[0] = new Vector2(0.5f, 0.5f);
        for (int i = 0; i < N; i++)
        {
            verts[i+1] = new Vector3(poly[i].x, y, poly[i].z);
            uvs[i+1]   = TopUV(poly[i].x, poly[i].z, cx, cz, maxR);
        }
        var tris = new int[N * 3];
        for (int i = 0; i < N; i++) { tris[i*3]=0; tris[i*3+1]=i+1; tris[i*3+2]=(i+1)%N+1; }
        var m = new Mesh(); m.vertices = verts; m.triangles = tris; m.uv = uvs;
        m.RecalculateNormals(); m.RecalculateBounds(); return m;
    }

    /// <summary>Mountain: a jagged low-poly cap — apex centre at <paramref name="y"/>, ring
    /// vertices dropped by deterministic per-vertex amounts (seeded by HexSeed). RecalculateNormals
    /// gives hard facets. The ring heights are cached in _capRingY so SetMountain can extrude the
    /// side walls to the SAME jagged rim (no gap).</summary>
    Mesh BuildMountainCap(Vector3[] poly, float y)
    {
        int N = poly.Length;
        if (N < 3) { _capRingY = new float[0]; return new Mesh(); }
        Vector3 c = Vector3.zero; foreach (var v in poly) c += v; c /= N;
        float cx = c.x, cz = c.z, maxR = 0.001f;
        foreach (var v in poly) maxR = Mathf.Max(maxR, Mathf.Sqrt((v.x-cx)*(v.x-cx)+(v.z-cz)*(v.z-cz)));

        _capRingY = new float[N];
        var verts = new Vector3[N + 1];
        var uvs   = new Vector2[N + 1];
        verts[0] = new Vector3(cx, y, cz);  uvs[0] = new Vector2(0.5f, 0.5f);
        uint s = HexSeed == 0u ? 1u : HexSeed;
        for (int i = 0; i < N; i++)
        {
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;            // deterministic xorshift
            float r    = (s & 0xFFFFu) / 65535f;
            float ry   = y - Mathf.Lerp(0.20f, 0.70f, r);       // ring sits below the apex, jagged
            _capRingY[i] = ry;
            verts[i+1] = new Vector3(poly[i].x, ry, poly[i].z);
            uvs[i+1]   = TopUV(poly[i].x, poly[i].z, cx, cz, maxR);
        }
        var tris = new int[N * 3];
        for (int i = 0; i < N; i++) { tris[i*3]=0; tris[i*3+1]=i+1; tris[i*3+2]=(i+1)%N+1; }
        var m = new Mesh(); m.vertices = verts; m.triangles = tris; m.uv = uvs;
        m.RecalculateNormals(); m.RecalculateBounds(); return m;
    }

    static Vector3[] ScalePoly(Vector3[] poly, float s)
    {
        var c = Vector3.zero;
        foreach (var v in poly) c += v;
        c /= poly.Length;
        var r = new Vector3[poly.Length];
        for (int i = 0; i < poly.Length; i++) r[i] = c + (poly[i]-c)*s;
        return r;
    }

    static Vector3[] Chaikin(Vector3[] poly, int passes)
    {
        var pts = new List<Vector3>(poly);
        for (int p = 0; p < passes; p++)
        {
            var next = new List<Vector3>(pts.Count * 2);
            int N = pts.Count;
            for (int i = 0; i < N; i++)
            { next.Add(Vector3.Lerp(pts[i],pts[(i+1)%N],0.25f));
              next.Add(Vector3.Lerp(pts[i],pts[(i+1)%N],0.75f)); }
            pts = next;
        }
        return pts.ToArray();
    }

    /// <summary>
    /// Creates a thin hex prism (bottom at <c>yBot</c>, top at <c>yTop</c>) so the
    /// MeshCollider has non-zero Y bounds and Physics.Raycast works reliably.
    /// Two back-to-back fan meshes share no side faces — only the AABB height matters.
    /// </summary>
    static Mesh BuildHitSlab(Vector3[] poly, float yBot = -0.05f, float yTop = 0.15f)
    {
        int N = poly.Length;
        var verts = new Vector3[2 * (N + 1)];
        var tris  = new int[2 * N * 3];

        Vector3 c = Vector3.zero;
        foreach (var v in poly) c += v;
        c /= N;

        for (int face = 0; face < 2; face++)
        {
            float y  = face == 0 ? yBot : yTop;
            int   vo = face * (N + 1);
            verts[vo] = new Vector3(c.x, y, c.z);
            for (int i = 0; i < N; i++)
                verts[vo + i + 1] = new Vector3(poly[i].x, y, poly[i].z);

            int to = face * N * 3;
            for (int i = 0; i < N; i++)
            {
                tris[to + i*3] = vo;
                if (face == 1)
                {
                    // Top face: reversed winding so normal points UP (+Y) — visible to
                    // the downward ray from the isometric camera above.
                    tris[to + i*3 + 1] = vo + i + 1;
                    tris[to + i*3 + 2] = vo + (i + 1) % N + 1;
                }
                else
                {
                    tris[to + i*3 + 1] = vo + (i + 1) % N + 1;
                    tris[to + i*3 + 2] = vo + i + 1;
                }
            }
        }

        var m = new Mesh();
        m.vertices  = verts;
        m.triangles = tris;
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    static Material MakeMat(Color c)
    {
        var m = new Material(Shader.Find("Unlit/Color") ?? Shader.Find("Standard"));
        m.color = c; return m;
    }

    /// <summary>
    /// Creates a Standard shader material that multiplies a pixel-art texture by the
    /// given tint colour.  Metallic and smoothness are zeroed so the surface looks flat
    /// (no specular highlights) while still being affected by ambient scene lighting.
    /// Tiling is 1× — one crisp 48px pattern per hex face.
    /// </summary>
    static Material MakeTexMat(Texture2D tex, Color tint)
    {
        // Unlit tinted texture → vivid, consistent terrain colour independent of lighting
        // (matches the rest of the unlit art). Falls back to Standard if the shader is missing.
        var sh = Shader.Find("HexConquest/UnlitTintedTexture") ?? Shader.Find("Standard");
        var m  = new Material(sh);
        m.color            = tint;
        m.mainTexture      = tex;
        // AUDIT M-d — one crisp 48px pattern per hex face (no mid-face seam from 2× tiling).
        m.mainTextureScale = new Vector2(1f, 1f);
        return m;
    }
}
