using System.Collections.Generic;

/// <summary>
/// Static data layer for the hex building-management feature (Phase 1).
/// No ScriptableObjects (the project uses none) — a plain code table, in the same
/// spirit as TerritoryGroup.Palette.
///
/// Buildings are placed on the 6 build slots of an owned regular hex.  Each Phase-1
/// building occupies a single slot (FootprintSlots == 1).  Modifiers:
///   • Per-tick income (Food/Wood/Stone/Mana) is summed in GameManager.PassiveIncomeCoroutine.
///   • AttackBonus / DefenceBonus (additive fractions) are summed in GameManager.LaunchBattle
///     and applied transiently in BattleUnit.
/// "Research speed" (Mage Tower) and "view enemy armies" (Tower) are intentional STUBS —
/// no research / vision systems exist yet (enemies will be other players later).
/// </summary>
public enum BuildingType
{
    None = 0,
    // District buildings (occupy 1 inner hex, built via the zoomed "Develop" flow)
    Mine, Farm, Lumberyard, Fort, Tower, MageTower, Village,
    // Whole-hex structures (occupy all 7 inner hexes, built via the "Settle" flow, no zoom)
    Town, City, Castle
}

/// <summary>UI grouping. Special = Mage Tower + Village; Settlement = whole-hex structures.</summary>
public enum BuildingCategory { Economy, Military, Special, Settlement }

/// <summary>Construction lifecycle of a single build slot.</summary>
public enum SlotState { Empty, UnderConstruction, Built }

public struct BuildCost
{
    public int Food, Wood, Stone, Mana;
    public BuildCost(int food, int wood, int stone, int mana)
    { Food = food; Wood = wood; Stone = stone; Mana = mana; }
}

public sealed class BuildingDef
{
    public BuildingType     Type;
    public string           DisplayName;
    public string           ShortTag;        // one-liner shown under the name in a row
    public string           Description;     // full text for the info popup
    public BuildingCategory Category;
    public BuildCost        Cost;
    public float            BuildSeconds;
    public int              FootprintSlots;  // always 1 in Phase 1 (forward-looking)
    public int              GlobalLimit;     // 0 = unlimited

    // Modifier payload
    public int   FoodPerTick, WoodPerTick, StonePerTick, ManaPerTick;
    public float AttackBonus, DefenceBonus;  // additive fractions, e.g. 0.15f = +15%
}

public static class BuildingDefs
{
    static readonly List<BuildingDef> _ordered = BuildTable();
    static readonly Dictionary<BuildingType, BuildingDef> _byType = Index(_ordered);

    public static BuildingDef Get(BuildingType t)
        => _byType.TryGetValue(t, out var d) ? d : null;

    /// <summary>All buildable types, in display order (used to build the menu).</summary>
    public static IReadOnlyList<BuildingDef> All => _ordered;

    static Dictionary<BuildingType, BuildingDef> Index(List<BuildingDef> list)
    {
        var d = new Dictionary<BuildingType, BuildingDef>();
        foreach (var b in list) d[b.Type] = b;
        return d;
    }

    // Costs/timers tuned for a short (~10s) test loop against the existing economy
    // (passive +1 per owned resource tile / 5s, plus the seeded starting stockpile).
    static List<BuildingDef> BuildTable() => new List<BuildingDef>
    {
        new BuildingDef {
            Type = BuildingType.Farm, DisplayName = "Farm", Category = BuildingCategory.Economy,
            ShortTag = "+2 Food / turn",
            Description = "Tilled fields and a small barn. Yields a steady +2 Food every income tick.",
            Cost = new BuildCost(0, 20, 0, 0), BuildSeconds = 10f, FootprintSlots = 1, GlobalLimit = 0,
            FoodPerTick = 2 },

        new BuildingDef {
            Type = BuildingType.Lumberyard, DisplayName = "Lumberyard", Category = BuildingCategory.Economy,
            ShortTag = "+2 Wood / turn",
            Description = "A sawmill and log stacks. Yields +2 Wood every income tick.",
            Cost = new BuildCost(0, 0, 15, 0), BuildSeconds = 10f, FootprintSlots = 1, GlobalLimit = 0,
            WoodPerTick = 2 },

        new BuildingDef {
            Type = BuildingType.Mine, DisplayName = "Mine", Category = BuildingCategory.Economy,
            ShortTag = "+2 Stone / turn",
            Description = "A timbered mine shaft cut into the earth. Yields +2 Stone every income tick.",
            Cost = new BuildCost(0, 30, 0, 0), BuildSeconds = 10f, FootprintSlots = 1, GlobalLimit = 0,
            StonePerTick = 2 },

        new BuildingDef {
            Type = BuildingType.Tower, DisplayName = "Watchtower", Category = BuildingCategory.Military,
            ShortTag = "+10% Defence",
            Description = "A watchtower. Grants +10% defence to armies attacking from this territory. "
                        + "Will later reveal nearby enemy armies (not yet active).",
            Cost = new BuildCost(0, 20, 40, 0), BuildSeconds = 10f, FootprintSlots = 1, GlobalLimit = 0,
            DefenceBonus = 0.10f },

        new BuildingDef {
            Type = BuildingType.Fort, DisplayName = "Fort", Category = BuildingCategory.Military,
            ShortTag = "+15% Atk, +25% Def",
            Description = "A stone keep. Armies attacking from this territory gain +15% attack and "
                        + "+25% defence.",
            Cost = new BuildCost(0, 40, 60, 0), BuildSeconds = 12f, FootprintSlots = 1, GlobalLimit = 0,
            AttackBonus = 0.15f, DefenceBonus = 0.25f },

        new BuildingDef {
            Type = BuildingType.MageTower, DisplayName = "Mage Tower", Category = BuildingCategory.Special,
            ShortTag = "+1 Mana, +10% Atk/Def (max 3)",
            Description = "An arcane spire. Produces +1 Mana per tick and grants +10% attack and "
                        + "defence. Will later boost research (not yet active). Limit 3.",
            Cost = new BuildCost(30, 30, 30, 0), BuildSeconds = 12f, FootprintSlots = 1, GlobalLimit = 3,
            ManaPerTick = 1, AttackBonus = 0.10f, DefenceBonus = 0.10f },

        new BuildingDef {
            Type = BuildingType.Village, DisplayName = "Village", Category = BuildingCategory.Special,
            ShortTag = "+1 Food, +1 Wood (max 3)",
            Description = "A cluster of homes. Yields +1 Food and +1 Wood per tick. Limit 3.",
            Cost = new BuildCost(40, 60, 20, 0), BuildSeconds = 12f, FootprintSlots = 1, GlobalLimit = 3,
            FoodPerTick = 1, WoodPerTick = 1 },

        // ── Whole-hex structures (occupy all 7 inner hexes; built via Settle, no zoom) ──
        new BuildingDef {
            Type = BuildingType.Town, DisplayName = "Town", Category = BuildingCategory.Settlement,
            ShortTag = "Whole hex · +3 Food, +2 Wood (max 2)",
            Description = "A bustling town filling the whole hex. Yields +3 Food and +2 Wood per tick. "
                        + "Occupies all 7 plots. Limit 2.",
            Cost = new BuildCost(40, 60, 40, 0), BuildSeconds = 15f, FootprintSlots = 7, GlobalLimit = 2,
            FoodPerTick = 3, WoodPerTick = 2 },

        new BuildingDef {
            Type = BuildingType.City, DisplayName = "City", Category = BuildingCategory.Settlement,
            ShortTag = "Whole hex · big income + Mana (max 1)",
            Description = "A great city filling the whole hex. Yields +4 Food, +4 Wood, +2 Stone and "
                        + "+1 Mana per tick. Occupies all 7 plots. Limit 1.",
            Cost = new BuildCost(80, 100, 80, 10), BuildSeconds = 18f, FootprintSlots = 7, GlobalLimit = 1,
            FoodPerTick = 4, WoodPerTick = 4, StonePerTick = 2, ManaPerTick = 1 },

        new BuildingDef {
            Type = BuildingType.Castle, DisplayName = "Castle", Category = BuildingCategory.Settlement,
            ShortTag = "Whole hex · +30% Def, +2 Stone (max 1)",
            Description = "A fortified castle filling the whole hex. Armies attacking from this "
                        + "territory gain +30% defence; yields +2 Stone per tick. Occupies all 7 plots. Limit 1.",
            Cost = new BuildCost(0, 80, 150, 0), BuildSeconds = 18f, FootprintSlots = 7, GlobalLimit = 1,
            StonePerTick = 2, DefenceBonus = 0.30f },
    };

    /// <summary>Whole-hex structures (Town/City/Castle) — placed via the Settle flow.</summary>
    public static IEnumerable<BuildingDef> Settlements
    {
        get { foreach (var d in _ordered) if (d.Category == BuildingCategory.Settlement) yield return d; }
    }

    public static bool IsWholeHex(BuildingType t)
    {
        var d = Get(t);
        return d != null && d.FootprintSlots >= HexTileSlots;
    }

    public const int HexTileSlots = 7;
}
