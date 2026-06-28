using System.Collections.Generic;

// ── Render-free seam for the realm economy simulation (RealmSim) ─────────────
// Pure C# interfaces — NO UnityEngine runtime types. The existing render-bound
// types (HexTile, SettlementBuilding, UnitData, GameManager.ArmyData, GameManager)
// implement these directly so RealmSim can run headless against the live game state.

/// <summary>One internal settlement building, viewed by the sim.</summary>
public interface IBuildingView
{
    BuildingKind Kind  { get; }
    int          Level { get; }
    SlotState    State { get; }
}

/// <summary>One army unit, viewed by the sim. CurrentHP is a LIVE setter (heals write back).</summary>
public interface IUnitView
{
    UnitData.UnitType Type       { get; }
    int               Men        { get; }   // R5 — regiment headcount (upkeep ×Men in RealmSim)
    bool              IsAlive    { get; }
    float             UpkeepFood { get; }
    float             UpkeepGold { get; }
    float             MaxHP      { get; }
    float             CurrentHP  { get; set; }
}

/// <summary>One army, viewed by the sim (upkeep + healing).</summary>
public interface IArmyView
{
    bool                     IsBusy      { get; }
    bool                     IsAlive     { get; }
    IRealmTile               CurrentTile { get; }
    IReadOnlyList<IUnitView> Units       { get; }
}

/// <summary>One owned realm tile (settlement shell + plots), viewed by the sim.</summary>
public interface IRealmTile
{
    SettleKind Settle          { get; }
    int        SettleTier      { get; }
    SlotState  SettleState     { get; }
    bool       HasSettlement   { get; }
    int        SettlePopulation { get; }
    void       SetSettlePopulation(int v);
    bool       SettleStarving  { get; set; }
    bool       IsOwned         { get; }

    int                          BuildingCount { get; }
    IReadOnlyList<IBuildingView> Buildings     { get; }
    IBuildingView                GetBuilding(BuildingKind kind);

    int BuiltStructureCount { get; }
    int SumStructureFood();
    int SumStructureWood();
    int SumStructureStone();
    int SumStructureMana();
    int SumStructureHousing();
    int SumBuildingHousing();

    // R6 — render-free access to one inner plot (or null) so RealmSim can sum Mine METAL yields
    // without a HexTile.SumStructure* helper. HexTile.GetSlot(int) satisfies this implicitly.
    SmallHexStructure GetSlot(int slot);
}

/// <summary>Read-only window onto the live realm/world state the sim queries each step.</summary>
public interface IRealmQuery
{
    IEnumerable<IRealmTile>  OwnedTiles();
    IReadOnlyList<IArmyView> Armies();
    int LivingMageCount();
    int LivingHumanCount();
}
