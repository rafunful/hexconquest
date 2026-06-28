using UnityEngine;

/// <summary>
/// P1 settlement system — pure DATA model (no Unity rendering deps), so the same
/// table ships to a headless server unchanged (MMO-portability decision, 2026-06-24).
///
/// Three buildable trees, 5 tiers each:
///   Capital  I..V        — founded by the player; balanced; net-positive Food alone.
///   Town     SmallTown.. — Money(+Mana) + Population, NO upkeep, no army cap.
///   Keep     Keep..      — Housing + ArmyCap + Food upkeep, little money.
///
/// Currency: GoldIncome -> Gold (the realm money treasury; renamed from Mana/Money in R0).
/// A separate Mana(magic) pool exists on GameManager (fed by Magic Towers in R3). Food/Wood/
/// Stone income comes from settlements (resource-tile harvest removed in R0; extractors in R3);
/// settlements SPEND Wood/Stone/Gold (one-time) and Food upkeep.
/// (Audit fix: Stone upkeep dropped entirely — Stone was structurally under-sourced.)
/// </summary>
// deprecated: Mine is a land improvement (StructureKind.Mine), not a settlement.
// The Mine value & its tier table are retained ONLY for back-compat (UIManager references the
// symbol); no code path lets a player FOUND a Mine settlement (see GameManager.CanBuildSettlement).
public enum SettleKind : byte { Capital = 0, Town = 1, Keep = 2, Mine = 3, None = 255 }

/// <summary>One tier's full data. Blittable / serializable / netcode-friendly.</summary>
public struct SettlementTier
{
    public SettleKind Kind;
    public byte   Tier;            // 1..5
    public string DisplayName;
    // one-time build/upgrade cost
    public int    CostFood, CostWood, CostStone, CostGold;
    public float  UpgradeSeconds;
    public byte   Footprint;       // filled inner hexes 1..7 (fill order [0,1,4,2,5,3,6])
    // per-5s-tick economy (pre-workforce; scaled by occupancy in the tick loop)
    public int    GoldIncome;      // -> Gold (money currency)
    public int    FoodIncome;
    public int    StoneIncome;     // -> Stone (Mine only; 0 for all other trees)
    public int    MetalIncome;     // R6 — -> Metal (6th resource); 0 for all settlement trees today
                                   // (Metal is produced by the Mine PLOT structure, see StructureCatalog)
    public int    Housing;         // + people cap
    public int    ArmyCapBonus;
    public int    UpkeepFood;      // Stone upkeep removed (audit B2)
    public float  DefenceBonus;    // additive into battle defMult, Min(1+Σ, 2.5)
}

public static class Settlements
{
    public const int TIERS_PER_TREE = 5;
    public const int MAX_TIER       = 5;

    /// <summary>Inner-slot fill order so footprint grows symmetrically 1→7.</summary>
    public static readonly int[] FillOrder = { 0, 1, 4, 2, 5, 3, 6 };

    // index = (int)Kind * 5 + (Tier - 1)
    static readonly SettlementTier[] Tiers =
    {
        // ── CAPITAL (founded; net-positive Food alone; no soft-lock) ──────────────
        // R4 rescale (user 2026-06-24): Housing caps are now realistic kingdom populations.
        T(SettleKind.Capital,1,"Capital",        0,  0,  0,  0,   8f, 3,  2, 4,  100000, 0, 0, 0.10f),
        T(SettleKind.Capital,2,"Citadel-Capital",40, 60, 30, 20,  30f, 4,  4, 6, 500000, 2, 1, 0.18f),
        T(SettleKind.Capital,3,"Royal Seat",     80,120, 90, 60,  60f, 5,  7, 9, 1250000, 4, 2, 0.28f),
        T(SettleKind.Capital,4,"Crown City",    150,220,200,140, 110f, 6, 11,12, 3500000, 6, 4, 0.40f),
        T(SettleKind.Capital,5,"Imperial Capital",260,380,380,300,180f,7, 16,16, 8000000, 8, 6, 0.55f),

        // ── TOWN (Money + Population, NO upkeep) ──────────────────────────────────
        T(SettleKind.Town,1,"Small Town",   0, 30, 10,  0,  15f, 1,  3, 1,  50000, 0, 0, 0.05f),
        T(SettleKind.Town,2,"Large Town",  20, 70, 40,  0,  35f, 2,  6, 2,  250000, 0, 0, 0.08f),
        T(SettleKind.Town,3,"City",        60,150,110, 40,  70f, 4, 11, 3, 500000, 0, 0, 0.12f),
        T(SettleKind.Town,4,"Metropolis", 120,280,240,120, 120f, 5, 18, 4, 1350000, 0, 0, 0.16f),
        T(SettleKind.Town,5,"Megalopolis",220,460,420,260, 190f, 7, 27, 6, 4500000, 0, 0, 0.20f),

        // ── KEEP (Housing + ArmyCap + Food upkeep; Stone upkeep removed) ──────────
        T(SettleKind.Keep,1,"Keep",        0, 40, 40,  0,  20f, 1, 0, 0,  25000, 2, 2, 0.25f),
        T(SettleKind.Keep,2,"Bastion",    20, 90,100,  0,  45f, 2, 1, 0,  75000, 3, 3, 0.40f),
        T(SettleKind.Keep,3,"Stronghold", 40,170,220, 40,  85f, 4, 1, 0, 175000, 4, 5, 0.60f),
        T(SettleKind.Keep,4,"Fortress",   90,300,400,120, 140f, 5, 2, 0, 300000, 5, 7, 0.85f),
        T(SettleKind.Keep,5,"Citadel",   160,480,640,260, 210f, 7, 2, 0, 600000, 6,10, 1.10f),

        // ── MINE (mountain-only; produces STONE, no housing/money, small food upkeep) ──
        TMine(1,"Mine",         0, 30,  0,  0,  18f, 1,  2, 0, 1, 0.05f),
        TMine(2,"Deep Mine",   20, 70,  0, 20,  40f, 2,  4, 0, 2, 0.08f),
        TMine(3,"Mineworks",   50,140, 20, 50,  75f, 4,  7, 0, 3, 0.12f),
        TMine(4,"Great Mine", 100,240, 60,110, 120f, 5, 11, 0, 4, 0.16f),
        TMine(5,"Deep Delvings",180,400,140,220,180f,7, 16, 0, 5, 0.20f),
    };

    // Stone upkeep removed entirely (audit B2), so there is no UpkeepStone parameter.
    static SettlementTier T(SettleKind k, int tier, string name,
                            int cf, int cw, int cs, int cg, float secs, int foot,
                            int gold, int food, int housing, int armyCap,
                            int upkF, float def)
    {
        return new SettlementTier
        {
            Kind = k, Tier = (byte)tier, DisplayName = name,
            CostFood = cf, CostWood = cw, CostStone = cs, CostGold = cg,
            UpgradeSeconds = secs, Footprint = (byte)foot,
            GoldIncome = gold, FoodIncome = food, StoneIncome = 0, MetalIncome = 0, Housing = housing,
            ArmyCapBonus = armyCap, UpkeepFood = upkF, DefenceBonus = def,
        };
    }

    // Mine factory — carries StoneIncome (the 15 base rows leave it 0). Keeps the
    // base T() signature untouched so existing rows don't churn (audit M5).
    static SettlementTier TMine(int tier, string name,
                                int cf, int cw, int cs, int cg, float secs, int foot,
                                int stone, int housing, int upkF, float def)
    {
        return new SettlementTier
        {
            Kind = SettleKind.Mine, Tier = (byte)tier, DisplayName = name,
            CostFood = cf, CostWood = cw, CostStone = cs, CostGold = cg,
            UpgradeSeconds = secs, Footprint = (byte)foot,
            GoldIncome = 0, FoodIncome = 0, StoneIncome = stone, MetalIncome = 0, Housing = housing,
            ArmyCapBonus = 0, UpkeepFood = upkF, DefenceBonus = def,
        };
    }

    public static SettlementTier Get(SettleKind kind, int tier)
    {
        tier = Mathf.Clamp(tier, 1, MAX_TIER);
        return Tiers[(int)kind * TIERS_PER_TREE + (tier - 1)];
    }

    public static bool IsMaxTier(int tier) => tier >= MAX_TIER;

    /// <summary>Number of inner slots filled for a given footprint (1..7), using FillOrder.</summary>
    public static int FootprintForTier(SettleKind kind, int tier) => Get(kind, tier).Footprint;

    /// <summary>The chooser offers Town or Keep on an owned empty hex; Capital is founded separately.</summary>
    public static string TreeName(SettleKind kind) => kind switch
    {
        SettleKind.Capital => "Capital",
        SettleKind.Town    => "Town",
        SettleKind.Keep    => "Keep",
        _ => "—",
    };

    /// <summary>R4 rescale (user 2026-06-24): population a freshly BUILT settlement seeds with
    /// (then grows toward its tier Housing cap). Capital 10k, Town/Keep 5k; Mine has no populace.</summary>
    public static int StartPop(SettleKind kind) => kind switch
    {
        SettleKind.Capital => 10000,
        SettleKind.Town    => 5000,
        SettleKind.Keep    => 5000,
        _                  => 0,
    };
}
