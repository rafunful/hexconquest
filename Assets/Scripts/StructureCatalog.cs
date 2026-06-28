using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// R3 small-hex PLOT structures — pure DATA model (no Unity rendering deps), mirroring
/// BuildingCatalog.cs / SettlementData.cs so the same table ships to a headless server unchanged
/// (MMO-portability).
///
/// Each OWNED, passable, NON-settlement large hex has 7 inner small-hex plots (HexTile.SlotWorldPos).
/// A plot can hold ONE structure, upgradable in place. Extractors (Farm/Lumberyard/Mine/MagicTower)
/// restore the Food/Wood/Stone/Mana economy R0 removed; their yields are FLAT (applied AFTER the
/// occupancy scaling in Tick, like Mana already is — see GameManager.RealmAgg.Flat* buckets). Village
/// adds Housing (realm cap) plus a little flat Food.
///
/// Biome gate: Farm→Plains/Oasis; Lumberyard→Forest; Mine→Hills/Mountain(foothill);
/// MagicTower→any passable land; Village→any passable non-mountain. The UI SHOWS all kinds and
/// DISABLES off-biome ones with a reason ("Needs Forest") for discoverability.
///
/// LEGACY NOTE: this is a SEPARATE catalog from BuildingCatalog (settlement-internal buildings) and
/// BuildingDef (old art-only primitives) — none of the three mix.
/// </summary>
public enum StructureKind : byte
{
    Farm = 0, Lumberyard, Mine, MagicTower, Village, Quarry,
    None = 255,
}

/// <summary>One structure level's full data. Blittable / serializable / netcode-friendly.</summary>
public struct StructureLevelDef
{
    public StructureKind Kind;
    public byte   Level;            // 1..MaxLevel(kind)
    public string DisplayName;      // base name (UI appends " L{Level}")
    public string ShortTag;         // one-line effect summary for the panel row
    public string Description;
    // one-time build/upgrade cost (5-resource: Food, Wood, Stone, Gold, Mana)
    public int    CostFood, CostWood, CostStone, CostGold, CostMana;
    public float  BuildSeconds;
    // FLAT per-tick yields (NOT occupancy-scaled — extractors are worked by realm labor)
    public int    FoodPerTick, WoodPerTick, StonePerTick, ManaPerTick;
    public int    MetalPerTick;     // R6 — Mine yields Metal (the new 6th resource); Quarry yields Stone
    public int    HousingBonus;     // -> a.Housing (raises PopCap + occupancy denominator), Village
}

public static class StructureCatalog
{
    // index = each entry keyed by (Kind, Level) in the dictionary; All preserves table order.
    static readonly StructureLevelDef[] Table =
    {
        // ── Farm (Food) — maxL3 ──────────────────────────────────────────────────────
        S(StructureKind.Farm,1,"Farm","+2 food/t","Tilled fields feed the realm.",
          0,20,0,0,0, 12f,  2,0,0,0, 0),
        S(StructureKind.Farm,2,"Farm","+3 food/t","Irrigated fields and granary.",
          0,40,10,5,0, 20f,  3,0,0,0, 0),
        S(StructureKind.Farm,3,"Farm","+5 food/t","Sprawling estates and mills.",
          0,75,25,15,0, 30f,  5,0,0,0, 0),

        // ── Lumberyard (Wood) — maxL3 ────────────────────────────────────────────────
        S(StructureKind.Lumberyard,1,"Lumberyard","+2 wood/t","Fellers work the treeline.",
          0,0,20,0,0, 12f,  0,2,0,0, 0),
        S(StructureKind.Lumberyard,2,"Lumberyard","+3 wood/t","A busy sawmill and yard.",
          0,15,40,5,0, 20f,  0,3,0,0, 0),
        S(StructureKind.Lumberyard,3,"Lumberyard","+5 wood/t","Great timber works.",
          0,35,70,15,0, 30f,  0,5,0,0, 0),

        // ── Mine (Metal) — maxL3 ─────────────────────────────────────────────────────
        // R6: the Mine now yields METAL (the 6th resource), not Stone. (Stone comes from the Quarry.)
        S(StructureKind.Mine,1,"Mine","+2 metal/t","A shaft sunk for ore.",
          0,30,0,0,0, 14f,  0,0,0,0, 0, 2),
        S(StructureKind.Mine,2,"Mine","+3 metal/t","Deeper galleries and lifts.",
          0,55,0,10,0, 22f,  0,0,0,0, 0, 3),
        S(StructureKind.Mine,3,"Mine","+5 metal/t","A sprawling ore-works.",
          0,95,0,25,0, 32f,  0,0,0,0, 0, 5),

        // ── Quarry (Stone) — maxL3 ⟨calibrate⟩ ────────────────────────────────────────
        S(StructureKind.Quarry,1,"Quarry","+2 stone/t","Cutters split the bedrock.",
          0,25,0,0,0, 14f,  0,0,2,0, 0),
        S(StructureKind.Quarry,2,"Quarry","+3 stone/t","Deeper benches and cranes.",
          0,50,0,10,0, 22f,  0,0,3,0, 0),
        S(StructureKind.Quarry,3,"Quarry","+5 stone/t","A vast open quarry.",
          0,90,0,25,0, 32f,  0,0,5,0, 0),

        // ── MagicTower (Mana) — maxL3 ────────────────────────────────────────────────
        S(StructureKind.MagicTower,1,"Magic Tower","+1 mana/t","A spire drawing raw mana.",
          20,20,20,0,0, 16f,  0,0,0,1, 0),
        S(StructureKind.MagicTower,2,"Magic Tower","+2 mana/t","A taller spire, brighter font.",
          40,40,40,10,0, 26f,  0,0,0,2, 0),
        S(StructureKind.MagicTower,3,"Magic Tower","+3 mana/t","An arcane beacon of power.",
          70,70,70,25,0, 38f,  0,0,0,3, 0),

        // ── Village (Housing + a little Food) — maxL5 ────────────────────────────────
        S(StructureKind.Village,1,"Village","+3 house +1 food","A hamlet on the land.",
          0,30,20,0,0, 16f,  1,0,0,0, 3),
        S(StructureKind.Village,2,"Village","+5 house +1 food","A growing village.",
          0,55,40,10,0, 26f,  1,0,0,0, 5),
        S(StructureKind.Village,3,"Village","+8 house +2 food","A thriving village.",
          0,95,70,25,0, 36f,  2,0,0,0, 8),
        S(StructureKind.Village,4,"Village","+12 house +2 food","A bustling township.",
          0,150,120,50,0, 48f,  2,0,0,0, 12),
        S(StructureKind.Village,5,"Village","+16 house +3 food","A populous town.",
          0,230,190,90,0, 60f,  3,0,0,0, 16),
    };

    // (Kind, Level) → def, plus the per-kind max level, built once from the table.
    static readonly Dictionary<(StructureKind, int), StructureLevelDef> ByKey;
    static readonly Dictionary<StructureKind, int> MaxLevels;
    static readonly List<StructureLevelDef> AllList;

    // Display order for the build chooser (all kinds, off-biome shown disabled).
    static readonly StructureKind[] AllKinds =
    {
        StructureKind.Farm, StructureKind.Lumberyard, StructureKind.Mine, StructureKind.Quarry,
        StructureKind.MagicTower, StructureKind.Village,
    };

    static StructureCatalog()
    {
        ByKey     = new Dictionary<(StructureKind, int), StructureLevelDef>();
        MaxLevels = new Dictionary<StructureKind, int>();
        AllList   = new List<StructureLevelDef>();
        foreach (var d in Table)
        {
            ByKey[(d.Kind, d.Level)] = d;
            AllList.Add(d);
            if (!MaxLevels.TryGetValue(d.Kind, out int mx) || d.Level > mx) MaxLevels[d.Kind] = d.Level;
        }
    }

    // Verbose positional factory, mirroring BuildingCatalog.B() — explicit rows, no churn.
    // `metal` is a trailing OPTIONAL arg (default 0) so only the Mine rows specify it — every other
    // row stays unchanged (no churn). Mine passes its yield here; Quarry/others leave it 0.
    static StructureLevelDef S(StructureKind kind, int level, string name, string tag, string desc,
                               int cf, int cw, int cs, int cg, int cm, float secs,
                               int food, int wood, int stone, int mana, int housing, int metal = 0)
    {
        return new StructureLevelDef
        {
            Kind = kind, Level = (byte)level, DisplayName = name, ShortTag = tag, Description = desc,
            CostFood = cf, CostWood = cw, CostStone = cs, CostGold = cg, CostMana = cm,
            // feature 3: a NEW build (level 1) takes 3s; an UPGRADE (level ≥2) takes 5s.
            // (The per-row `secs` literals are now ignored — kept to avoid churning every row.)
            BuildSeconds = level <= 1 ? 3f : 5f,
            FoodPerTick = food, WoodPerTick = wood, StonePerTick = stone, ManaPerTick = mana,
            MetalPerTick = metal, HousingBonus = housing,
        };
    }

    /// <summary>The level def for (kind, level); clamped to [1, MaxLevel(kind)].</summary>
    public static StructureLevelDef Get(StructureKind kind, int level)
    {
        int mx = MaxLevel(kind);
        level = Mathf.Clamp(level, 1, mx < 1 ? 1 : mx);
        return ByKey.TryGetValue((kind, level), out var d) ? d : default;
    }

    /// <summary>Highest defined level for a kind (0 for undefined kinds).</summary>
    public static int MaxLevel(StructureKind kind) =>
        MaxLevels.TryGetValue(kind, out int mx) ? mx : 0;

    /// <summary>Every defined structure level, in table order.</summary>
    public static IReadOnlyList<StructureLevelDef> All => AllList;

    /// <summary>All structure kinds in display order (off-biome ones shown disabled in the UI).</summary>
    public static IReadOnlyList<StructureKind> AllBuildableKinds => AllKinds;

    /// <summary>Base display name for a kind (level-1 row's name; "—" for undefined kinds).</summary>
    public static string DisplayName(StructureKind kind) =>
        ByKey.TryGetValue((kind, 1), out var d) ? d.DisplayName : "—";

    /// <summary>Biome gate (R3): can this kind be founded on a hex with the given biome / mountain
    /// flag? Farm→Plains/Oasis; Lumberyard→Forest; Mine→Hills/Mountain(foothill); MagicTower→any
    /// land; Village→any non-mountain. Passability/ownership/settlement are checked by the caller.</summary>
    public static bool BuildableOn(StructureKind kind, BiomeType biome, bool isMountain)
    {
        switch (kind)
        {
            case StructureKind.Farm:
                return biome == BiomeType.Plains || biome == BiomeType.Oasis;
            case StructureKind.Lumberyard:
                // R3 audit: also allow Plains (scattered woodland) so realms without Forest aren't
                // soft-locked out of Wood — Lumberyard is the ONLY Wood source. Forest stays ideal.
                return biome == BiomeType.Forest || biome == BiomeType.Plains;
            case StructureKind.Mine:
                return biome == BiomeType.Hills || biome == BiomeType.Mountain || isMountain;
            case StructureKind.Quarry:
                // R6 — Stone source: Quarry on Hills/Plains (Mine stays Hills/Mountain for Metal).
                return biome == BiomeType.Hills || biome == BiomeType.Plains;
            case StructureKind.MagicTower:
                return biome != BiomeType.None;                       // any passable land
            case StructureKind.Village:
                return biome != BiomeType.None && !isMountain && biome != BiomeType.Mountain;
            default:
                return false;
        }
    }

    /// <summary>Human reason a kind is gated off this hex's biome (for the disabled tooltip).</summary>
    public static string BiomeRequirement(StructureKind kind)
    {
        switch (kind)
        {
            case StructureKind.Farm:       return "Needs Plains or Oasis";
            case StructureKind.Lumberyard: return "Needs Forest or Plains";
            case StructureKind.Mine:       return "Needs Hills or Mountain";
            case StructureKind.Quarry:     return "Needs Hills or Plains";
            case StructureKind.MagicTower: return "Needs passable land";
            case StructureKind.Village:    return "Not on mountains";
            default:                       return "Unavailable here";
        }
    }

    /// <summary>True if ANY structure kind is buildable on this hex's biome (used to gate the
    /// "Develop Plots" entry point). Ownership / passability / settlement are checked by the caller.</summary>
    public static bool AnyBuildable(HexTile hex)
    {
        if (hex == null) return false;
        for (int i = 0; i < AllKinds.Length; i++)
            if (BuildableOn(AllKinds[i], hex.Biome, hex.IsMountain)) return true;
        return false;
    }
}
