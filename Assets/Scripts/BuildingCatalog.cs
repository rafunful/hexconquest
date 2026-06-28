using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// R2 settlement-building system — pure DATA model (no Unity rendering deps), mirroring
/// SettlementData.cs so the same table ships to a headless server unchanged (MMO-portability).
///
/// A built settlement SHELL (SettleKind/SettleTier on HexTile) becomes a CONTAINER of upgradable
/// internal buildings. One of each kind per settlement, slot-capped at 2 + SettleTier. Modifiers
/// are additive and folded into the realm aggregation (Gold/Food/Mana/Housing/ArmyCap) and battle
/// (DefenceBonus). Availability = AvailableFor(SettleKind): Mine→none, Town/Keep→universal,
/// Capital→universal + capital-only.
///
/// LEGACY NOTE: BuildingDef.cs / BuildingType / BuildingDefs is the old art-only primitive table
/// (referenced by BuildingArt.cs). This is a SEPARATE gameplay catalog — the two never mix.
/// </summary>
public enum BuildingKind : byte
{
    // ── Universal (Town / Keep / Capital) ──
    Market = 0, Housing, Walls, Tavern, Smithy, Shrine, Barracks, Apothecary,
    // ── Capital-only ──
    RoyalPalace, RoyalBarracks, GrandArena, RoyalLibrary, AdventurersTavern, RoyalForge,
    // ── Deferred (enum stubs only — NOT in the catalog table, NOT offered by AvailableFor) ──
    Roads, Bank, Council, Embassy,
    // ── R5 research layer — University (capital-only, gates research) + Library (universal, speeds it).
    //    Appended at the end so existing enum values are unchanged (no save system → migration-free). ──
    University, Library,
    // ── R5 Stage 2 (Development) — Magic Tower (mage/Shrine upgrade target). Embassy + Market reuse the
    //    pre-existing enum members above. Appended → existing values unchanged. ──
    MagicTower,
    None = 255,
}

/// <summary>One building level's full data. Blittable / serializable / netcode-friendly.</summary>
public struct BuildingLevelDef
{
    public BuildingKind Kind;
    public byte   Level;            // 1..MaxLevel(kind)
    public string DisplayName;      // base name (UI appends " L{Level}")
    public string ShortTag;         // one-line effect summary for the panel row
    public string Description;
    // one-time build/upgrade cost (5-resource: Food, Wood, Stone, Gold, Mana)
    public int    CostFood, CostWood, CostStone, CostGold, CostMana;
    public float  BuildSeconds;
    // additive modifier payload (folded into realm aggregation / battle)
    public int    GoldPerTick;      // -> a.BaseGold (occupancy-scaled, like shell income)
    public int    FoodPerTick;      // -> a.BaseFood (occupancy-scaled)
    public int    ManaPerTick;      // -> a.BaseMana (applied FLAT in Tick)
    public int    HousingBonus;     // -> a.Housing (raises PopCap + occupancy denominator)
    public int    ArmyCapBonus;     // -> a.ArmyCapBonus (always-active, not B1-gated)
    public float  DefenceBonus;     // additive into battle defMult, Min(1+Σ, 2.5)
    // R4-forward flags — carried but UNUSED now (no recruit/heal effect until R4)
    public bool   EnablesRecruit;
    public float  HealRate;
}

public static class BuildingCatalog
{
    // ── Kind groupings (kept in display order) ──────────────────────────────────
    static readonly BuildingKind[] Universal =
    {
        BuildingKind.Market, BuildingKind.Housing, BuildingKind.Walls, BuildingKind.Tavern,
        BuildingKind.Smithy, BuildingKind.Shrine, BuildingKind.Barracks, BuildingKind.Apothecary,
        BuildingKind.Library,   // R5 — universal research-speed building (counted by GameManager.CountBuildings)
        // R5 Stage 2 — research-gated builds (OFFERED here, but GameManager.CanBuildBuilding + the UI
        // build list HIDE them until their unlock node is researched, via GameManager.IsBuildingUnlocked).
        BuildingKind.MagicTower, BuildingKind.Embassy,
    };
    static readonly BuildingKind[] CapitalOnly =
    {
        BuildingKind.RoyalPalace, BuildingKind.RoyalBarracks, BuildingKind.GrandArena,
        BuildingKind.RoyalLibrary, BuildingKind.AdventurersTavern, BuildingKind.RoyalForge,
        BuildingKind.University,   // R5 — capital-only; tier-3 gate enforced in GameManager.CanBuildBuilding
    };

    // index = each entry keyed by (Kind, Level) in the dictionary; All preserves table order.
    static readonly BuildingLevelDef[] Table =
    {
        // ── UNIVERSAL ──────────────────────────────────────────────────────────────
        // Market (Gold) — maxL3
        B(BuildingKind.Market,1,"Market","+2 gold/t","A market square; merchants pay their dues.",
          0,30,20,0,0, 12f,  2,0,0,0,0, 0f, false,0f),
        B(BuildingKind.Market,2,"Market","+4 gold/t","A busier market with covered stalls.",
          0,55,40,10,0, 20f,  4,0,0,0,0, 0f, false,0f),
        B(BuildingKind.Market,3,"Market","+7 gold/t","A grand bazaar drawing traders from afar.",
          0,95,70,25,0, 32f,  7,0,0,0,0, 0f, false,0f),

        // Housing (Housing + slight Gold) — maxL3
        B(BuildingKind.Housing,1,"Housing","+3 house +1 gold","Homes raise the population cap.",
          0,25,15,0,0, 12f,  1,0,0,3,0, 0f, false,0f),
        B(BuildingKind.Housing,2,"Housing","+6 house +1 gold","Denser housing for a growing populace.",
          0,45,30,5,0, 20f,  1,0,0,6,0, 0f, false,0f),
        B(BuildingKind.Housing,3,"Housing","+10 house +2 gold","Tenements pack in the populace.",
          0,80,55,15,0, 32f,  2,0,0,10,0, 0f, false,0f),

        // Walls (Defence) — maxL3
        B(BuildingKind.Walls,1,"Walls","+15% defence","Timber palisade and ditch.",
          0,10,40,0,0, 14f,  0,0,0,0,0, 0.15f, false,0f),
        B(BuildingKind.Walls,2,"Walls","+25% defence","Stone curtain walls.",
          0,20,80,10,0, 24f,  0,0,0,0,0, 0.25f, false,0f),
        B(BuildingKind.Walls,3,"Walls","+40% defence","High battlements and towers.",
          0,40,150,25,0, 36f,  0,0,0,0,0, 0.40f, false,0f),

        // Tavern (Gold + Food) — maxL2
        B(BuildingKind.Tavern,1,"Tavern","+1 gold +1 food","Ale, board, and a little coin.",
          20,30,10,0,0, 12f,  1,1,0,0,0, 0f, false,0f),
        B(BuildingKind.Tavern,2,"Tavern","+2 gold +1 food","A bustling inn on the trade road.",
          40,60,25,10,0, 20f,  2,1,0,0,0, 0f, false,0f),

        // Smithy (ArmyCap) — maxL2
        B(BuildingKind.Smithy,1,"Smithy","+1 army cap","Forges arms for more soldiers.",
          0,30,40,0,0, 14f,  0,0,0,0,1, 0f, false,0f),
        B(BuildingKind.Smithy,2,"Smithy","+2 army cap","A war-forge supplying the host.",
          0,55,80,15,0, 24f,  0,0,0,0,2, 0f, false,0f),

        // Shrine (Mana) — maxL2
        B(BuildingKind.Shrine,1,"Shrine","+1 mana/t","A shrine channels a trickle of mana.",
          20,20,20,0,0, 14f,  0,0,1,0,0, 0f, false,0f),
        B(BuildingKind.Shrine,2,"Shrine","+2 mana/t","A consecrated temple of greater power.",
          40,40,40,10,0, 24f,  0,0,2,0,0, 0f, false,0f),

        // Barracks (enables recruiting — grants NO army slots; armies are unlocked by research) — maxL1
        B(BuildingKind.Barracks,1,"Barracks","trains soldiers","Trains the levy — muster soldiers here.",
          0,40,40,20,0, 16f,  0,0,0,0,0, 0f, true,0f),

        // Apothecary (STUB heal — no effect now) — maxL1
        B(BuildingKind.Apothecary,1,"Apothecary","heals (soon)","Tends the wounded. (healing active in a later update)",
          20,30,30,0,0, 16f,  0,0,0,0,0, 0f, false,0.15f),

        // ── CAPITAL-ONLY ────────────────────────────────────────────────────────────
        // RoyalPalace (Gold + Housing) — maxL1
        B(BuildingKind.RoyalPalace,1,"Royal Palace","+3 gold +4 house","Seat of the crown; draws coin and courtiers.",
          0,80,80,40,0, 20f,  3,0,0,4,0, 0f, false,0f),

        // RoyalBarracks — the CAPITAL's renamed Barracks (feature 5): functionally IDENTICAL to
        // the universal Barracks (same cost / recruit, grants NO army slots, maxL1) — differs only in name.
        B(BuildingKind.RoyalBarracks,1,"Royal Barracks","trains soldiers","The royal host's quarters — muster soldiers here.",
          0,40,40,20,0, 16f,  0,0,0,0,0, 0f, true,0f),

        // GrandArena (Gold) — maxL1
        B(BuildingKind.GrandArena,1,"Grand Arena","+4 gold/t","Games and spectacle fill the treasury.",
          0,100,80,50,0, 22f,  4,0,0,0,0, 0f, false,0f),

        // RoyalLibrary (STUB research — small mana now). Audit fix: dropped the circular 20-Mana
        // build cost — Shrine was the ONLY mana source and this was the ONLY mana sink, a closed
        // loop. Paid in gold instead; Mana now just accumulates until a real consumer ships (R4).
        B(BuildingKind.RoyalLibrary,1,"Royal Library","+1 mana/t","Scholars at study. (research in a later update)",
          0,80,80,80,0, 24f,  0,0,1,0,0, 0f, false,0f),

        // AdventurersTavern (STUB heroes — small gold now) — maxL1
        B(BuildingKind.AdventurersTavern,1,"Adventurers' Tavern","+2 gold/t","A haunt for sellswords. (heroes in a later update)",
          60,80,40,40,0, 22f,  2,0,0,0,0, 0f, false,0f),

        // RoyalForge (STUB equipment — no effect now) — maxL1
        B(BuildingKind.RoyalForge,1,"Royal Forge","equipment (soon)","Masterwork smithing. (equipment in a later update)",
          0,100,150,60,0, 26f,  0,0,0,0,0, 0f, false,0f),

        // ── R5 RESEARCH LAYER ─────────────────────────────────────────────────────────
        // University (capital-only, tier≥3) — maxL4. Its LEVEL gates research depth (UniLevelReq on
        // ResearchCatalog nodes) and the Economy builder-slot curve. Small Mana/tick like a library.
        // ⟨calibrate⟩ costs rise in Gold+Stone+Mana per level.
        B(BuildingKind.University,1,"University","research L1","A hall of learning — unlocks the research tree.",
          0,100,150,120,40, 24f,  0,0,1,0,0, 0f, false,0f),
        B(BuildingKind.University,2,"University","research L2","Lecture halls and a growing archive.",
          0,120,200,200,80, 24f,  0,0,1,0,0, 0f, false,0f),
        B(BuildingKind.University,3,"University","research L3","A renowned seat of scholarship.",
          0,160,280,320,140, 24f,  0,0,2,0,0, 0f, false,0f),
        B(BuildingKind.University,4,"University","research L4","The realm's foremost academy.",
          0,220,380,500,220, 24f,  0,0,2,0,0, 0f, false,0f),
        // L5 — reachable only at a tier-5 capital; gates the top Roads tier (dev_road5 needs Uni L5).
        B(BuildingKind.University,5,"University","research L5","The grandest academy in the known world.",
          0,300,500,750,320, 24f,  0,0,3,0,0, 0f, false,0f),

        // Library (universal) — maxL2. Cheap +1 mana/tick; each built Library speeds research
        // (counted by GameManager.CountBuildings(Library) → libMult, no modifier field needed).
        B(BuildingKind.Library,1,"Library","+1 mana · faster research","Scholars at study speed your research.",
          0,60,40,40,0, 16f,  0,0,1,0,0, 0f, false,0f),
        B(BuildingKind.Library,2,"Library","+1 mana · faster research","A greater library and reading rooms.",
          0,100,70,80,20, 24f,  0,0,1,0,0, 0f, false,0f),

        // ── R5 STAGE 2 (Development — research-gated builds) ────────────────────────────
        // Magic Tower (universal) — the mage/Shrine UPGRADE TARGET: strong Mana income. maxL2.
        // Unbuildable until the "Arcane Order" (dev_magictower) node is researched (unlock gate).
        B(BuildingKind.MagicTower,1,"Magic Tower","+3 mana/t","A tower of mages channelling raw mana.",
          0,60,100,60,40, 24f,  0,0,3,0,0, 0f, false,0f),
        B(BuildingKind.MagicTower,2,"Magic Tower","+5 mana/t","A spire of archmages; mana wells up.",
          0,100,160,120,80, 24f,  0,0,5,0,0, 0f, false,0f),

        // Embassy (universal) — Alliances building. Functional placeholder: a modest +2 gold/tick now;
        // full diplomacy ships in a later update. Unbuildable until "Embassy" (dev_alliance) is researched.
        B(BuildingKind.Embassy,1,"Embassy","+2 gold · alliances (soon)","Seat of envoys. (diplomacy in a later update)",
          0,80,60,60,0, 24f,  2,0,0,0,0, 0f, false,0f),
    };

    // (Kind, Level) → def, plus the per-kind max level, built once from the table.
    static readonly Dictionary<(BuildingKind, int), BuildingLevelDef> ByKey;
    static readonly Dictionary<BuildingKind, int> MaxLevels;
    static readonly List<BuildingLevelDef> AllList;

    static BuildingCatalog()
    {
        ByKey     = new Dictionary<(BuildingKind, int), BuildingLevelDef>();
        MaxLevels = new Dictionary<BuildingKind, int>();
        AllList   = new List<BuildingLevelDef>();
        foreach (var d in Table)
        {
            ByKey[(d.Kind, d.Level)] = d;
            AllList.Add(d);
            if (!MaxLevels.TryGetValue(d.Kind, out int mx) || d.Level > mx) MaxLevels[d.Kind] = d.Level;
        }
    }

    // Verbose positional factory, mirroring SettlementData.T() — explicit rows, no churn.
    static BuildingLevelDef B(BuildingKind kind, int level, string name, string tag, string desc,
                              int cf, int cw, int cs, int cg, int cm, float secs,
                              int gold, int food, int mana, int housing, int armyCap,
                              float def, bool recruit, float heal)
    {
        return new BuildingLevelDef
        {
            Kind = kind, Level = (byte)level, DisplayName = name, ShortTag = tag, Description = desc,
            CostFood = cf, CostWood = cw, CostStone = cs, CostGold = cg, CostMana = cm,
            // feature 3: a NEW build (level 1) takes 3s; an UPGRADE (level ≥2) takes 5s.
            // (The per-row `secs` literals are now ignored — kept to avoid churning every row.)
            BuildSeconds = level <= 1 ? 3f : 5f,
            GoldPerTick = gold, FoodPerTick = food, ManaPerTick = mana,
            HousingBonus = housing, ArmyCapBonus = armyCap, DefenceBonus = def,
            EnablesRecruit = recruit, HealRate = heal,
        };
    }

    /// <summary>The level def for (kind, level); clamped to [1, MaxLevel(kind)].</summary>
    public static BuildingLevelDef Get(BuildingKind kind, int level)
    {
        int mx = MaxLevel(kind);
        level = Mathf.Clamp(level, 1, mx < 1 ? 1 : mx);
        return ByKey.TryGetValue((kind, level), out var d) ? d : default;
    }

    /// <summary>Highest defined level for a kind (0 for deferred/undefined kinds).</summary>
    public static int MaxLevel(BuildingKind kind) =>
        MaxLevels.TryGetValue(kind, out int mx) ? mx : 0;

    /// <summary>True for buildings only foundable in a Capital settlement.</summary>
    public static bool IsCapitalOnly(BuildingKind kind)
    {
        for (int i = 0; i < CapitalOnly.Length; i++) if (CapitalOnly[i] == kind) return true;
        return false;
    }

    /// <summary>Kinds a settlement of this shell may build: Mine→none; Town/Keep→universal;
    /// Capital→universal + capital-only. Deferred kinds are never offered.</summary>
    public static IReadOnlyList<BuildingKind> AvailableFor(SettleKind settle)
    {
        switch (settle)
        {
            case SettleKind.Town:
            case SettleKind.Keep:
                return Universal;
            case SettleKind.Capital:
                return s_capitalAvailable ??= BuildCapitalAvailable();
            default: // Mine / None
                return System.Array.Empty<BuildingKind>();
        }
    }
    static BuildingKind[] s_capitalAvailable;
    static BuildingKind[] BuildCapitalAvailable()
    {
        // feature 5: the capital offers "Royal Barracks" (capital-only) IN PLACE OF the universal
        // "Barracks" — so exclude Barracks from the capital's universal slice.
        var uni = new List<BuildingKind>(Universal.Length);
        foreach (var k in Universal) if (k != BuildingKind.Barracks) uni.Add(k);
        var list = new BuildingKind[uni.Count + CapitalOnly.Length];
        uni.CopyTo(list, 0);
        System.Array.Copy(CapitalOnly, 0, list, uni.Count, CapitalOnly.Length);
        return list;
    }

    /// <summary>Every defined building level, in table order.</summary>
    public static IReadOnlyList<BuildingLevelDef> All => AllList;

    /// <summary>Base display name for a kind (level-1 row's name; "—" for deferred kinds).</summary>
    public static string DisplayName(BuildingKind kind) =>
        ByKey.TryGetValue((kind, 1), out var d) ? d.DisplayName : "—";
}
