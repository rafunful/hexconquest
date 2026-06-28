using System.Collections.Generic;

/// <summary>
/// R5 research layer — pure DATA node table (no Unity runtime types beyond the enums/structs here),
/// mirroring BuildingCatalog/StructureCatalog so it ships unchanged to a headless server. Defines the
/// research tech-tree: a flat list of nodes, each with a tab, cost, University-level gate, prerequisite
/// and a single tagged EFFECT that GameManager.CompleteResearch dispatches on completion.
///
/// Stage 1 scope: Military (army-slot unlocks), Economy (per-resource production %, builder-slot
/// limiter, 2nd research slot is in Development), Development (Efficiency + 2nd research slot). The
/// table is the SOLE source of truth — the UI renders generically off it, so Stage 2 just adds rows.
/// </summary>
public enum ResearchTab : byte { Military, Economy, Development }

public enum ResearchEffect : byte
{
    ArmySlots,     // Payload = target army count (2..5)            -> GameManager.SetArmySlots
    ProdPercent,   // Payload = resource index 0..5 (F,W,S,G,Ma,Me) -> RealmSim.ProdMult[r] += EffectPct
    BuilderSlot,   // Payload = target concurrent-build limit (2,3) -> GameManager build limiter
    ResearchSlot,  // unlocks a 2nd concurrent research slot         -> ResearchState.ResearchSlots = 2
    Efficiency,    // EffectPct cut to research + build/upgrade time -> ResearchState.EfficiencyPct
    // ── Stage 2 (Development) ──
    Roads,         // Payload = road tier 1..5  -> ResearchState.RoadTier (army move bonus + road gold)
    UnlockBuilding,// Payload = (int)BuildingKind -> GameManager makes that building buildable
    MarketCharter, // unlocks the on-map resource-exchange feature   -> GameManager._marketCharter
}

/// <summary>One research node's full static data. Blittable / netcode-friendly.</summary>
public struct ResearchNodeDef
{
    public string         Id, DisplayName, ShortTag, Description;
    public ResearchTab    Tab;
    public ResearchEffect Effect;
    public int            Payload;     // army count / resource idx / build-limit target
    public float          EffectPct;   // production %, efficiency %, etc. (0 when unused)
    public int            CostGold, CostMana;
    public byte           UniLevelReq; // min University level to RESEARCH this node
    public string         PrereqId;    // node id that must be researched first ("" = none)
}

public static class ResearchCatalog
{
    // Resource indices used by ProdPercent nodes — MUST match RealmSim.ProdMult ordering.
    public const int R_FOOD = 0, R_WOOD = 1, R_STONE = 2, R_GOLD = 3, R_MANA = 4, R_METAL = 5;

    // Base research time (seconds) before empire-tax / library / efficiency scaling. ⟨calibrate⟩
    public const float BASE_SECS = 5f;

    static readonly ResearchNodeDef[] Table =
    {
        // ── MILITARY (4 linear nodes — army-slot unlocks; gated University L1/L2/L3/L4 + prior node) ──
        N("mil_army2","Standing Army","army slots → 2","Raise a second field army.",
          ResearchTab.Military, ResearchEffect.ArmySlots, 2, 0f, 150,0,   1, ""),
        N("mil_army3","War Host","army slots → 3","Field a third army across the realm.",
          ResearchTab.Military, ResearchEffect.ArmySlots, 3, 0f, 300,40,  2, "mil_army2"),
        N("mil_army4","Grand Host","army slots → 4","Marshal a fourth standing army.",
          ResearchTab.Military, ResearchEffect.ArmySlots, 4, 0f, 500,100, 3, "mil_army3"),
        N("mil_army5","Imperial Host","army slots → 5","The full imperial host — five armies.",
          ResearchTab.Military, ResearchEffect.ArmySlots, 5, 0f, 800,200, 4, "mil_army4"),

        // ── ECONOMY (per-resource production % + builder-slot limiter) ──
        N("eco_food","Irrigation","+25% food","Irrigated fields yield more food.",
          ResearchTab.Economy, ResearchEffect.ProdPercent, R_FOOD,  0.25f, 120,0,  1, ""),
        N("eco_wood","Forestry","+25% wood","Managed woodlands yield more timber.",
          ResearchTab.Economy, ResearchEffect.ProdPercent, R_WOOD,  0.25f, 120,0,  1, ""),
        N("eco_stone","Quarrying","+25% stone","Better quarrying yields more stone.",
          ResearchTab.Economy, ResearchEffect.ProdPercent, R_STONE, 0.25f, 160,0,  2, ""),
        N("eco_gold","Coinage","+25% gold","Sound coinage swells the treasury.",
          ResearchTab.Economy, ResearchEffect.ProdPercent, R_GOLD,  0.25f, 200,0,  2, ""),
        N("eco_metal","Metallurgy","+25% metal","Improved smelting yields more metal.",
          ResearchTab.Economy, ResearchEffect.ProdPercent, R_METAL, 0.25f, 200,0,  3, ""),
        N("eco_mana","Attunement","+25% mana","Attuned shrines channel more mana.",
          ResearchTab.Economy, ResearchEffect.ProdPercent, R_MANA,  0.25f, 200,60, 3, ""),
        // Builder-slot limiter: concurrent constructions 1 → 2 (Uni L1) → 3 (Uni L4).
        N("eco_build2","Master Builders","+1 build slot (2)","Two constructions may proceed at once.",
          ResearchTab.Economy, ResearchEffect.BuilderSlot, 2, 0f, 250,0,  1, ""),
        N("eco_build3","Guild of Architects","+1 build slot (3)","Three constructions may proceed at once.",
          ResearchTab.Economy, ResearchEffect.BuilderSlot, 3, 0f, 450,80, 4, "eco_build2"),

        // ── DEVELOPMENT (engine nodes wired Stage 1; Stage 2 adds roads / mage / market / alliances) ──
        N("dev_eff","Efficiency","−15% build & research time","Streamlined works cut build and research time.",
          ResearchTab.Development, ResearchEffect.Efficiency, 0, 0.15f, 200,0, 1, ""),
        N("dev_slot","Scholars' Wing","2nd research slot","Pursue two research projects at once.",
          ResearchTab.Development, ResearchEffect.ResearchSlot, 0, 0f, 400,80, 3, ""),

        // ── Stage 2 — ROADS (5 tiers; each gated University level ≥ tier + prior road node). Each tier
        //    grants a realm-wide army MOVE-SPEED bonus + flat road GOLD income (escalating per tier). ──
        N("dev_road1","Roads","+move +2 gold","Dirt roads speed your armies and trade.",
          ResearchTab.Development, ResearchEffect.Roads, 1, 0f, 150,0,   1, ""),
        N("dev_road2","Paved Roads","+move +4 gold","Paved roads quicken march and commerce.",
          ResearchTab.Development, ResearchEffect.Roads, 2, 0f, 300,0,   2, "dev_road1"),
        N("dev_road3","Highways","+move +7 gold","Royal highways link the realm.",
          ResearchTab.Development, ResearchEffect.Roads, 3, 0f, 450,40,  3, "dev_road2"),
        N("dev_road4","Imperial Roads","+move +11 gold","An imperial road network spans the land.",
          ResearchTab.Development, ResearchEffect.Roads, 4, 0f, 600,100, 4, "dev_road3"),
        N("dev_road5","Grand Causeways","+move +16 gold","Grand causeways carry the host at speed.",
          ResearchTab.Development, ResearchEffect.Roads, 5, 0f, 800,160, 5, "dev_road4"),

        // ── Stage 2 — MAGE → MAGIC TOWER (unlocks the Magic Tower building: the mage/Shrine upgrade
        //    target — strong Mana income). Payload = (int)BuildingKind.MagicTower. ──
        N("dev_magictower","Arcane Order","unlocks Magic Tower","Found an arcane order — raise Magic Towers.",
          ResearchTab.Development, ResearchEffect.UnlockBuilding, (int)BuildingKind.MagicTower, 0f, 250,80, 2, ""),

        // ── Stage 2 — ALLIANCES → EMBASSY (unlocks the Embassy building; functional placeholder). ──
        N("dev_alliance","Embassy","unlocks Embassy","Open embassies — diplomacy in a later update.",
          ResearchTab.Development, ResearchEffect.UnlockBuilding, (int)BuildingKind.Embassy, 0f, 300,0, 3, ""),

        // ── Stage 2 — MARKET CHARTER (unlocks the on-map resource-exchange feature). ──
        N("dev_market","Trade Charter","on-map exchange","Charter trade — exchange resources on the map.",
          ResearchTab.Development, ResearchEffect.MarketCharter, 0, 0f, 250,0, 2, ""),
    };

    static readonly Dictionary<string, ResearchNodeDef> ById;
    static readonly List<ResearchNodeDef> AllList;

    static ResearchCatalog()
    {
        ById    = new Dictionary<string, ResearchNodeDef>();
        AllList = new List<ResearchNodeDef>();
        foreach (var n in Table) { ById[n.Id] = n; AllList.Add(n); }
    }

    static ResearchNodeDef N(string id, string name, string tag, string desc,
                             ResearchTab tab, ResearchEffect effect, int payload, float pct,
                             int costGold, int costMana, byte uniReq, string prereq)
    {
        return new ResearchNodeDef
        {
            Id = id, DisplayName = name, ShortTag = tag, Description = desc,
            Tab = tab, Effect = effect, Payload = payload, EffectPct = pct,
            CostGold = costGold, CostMana = costMana, UniLevelReq = uniReq, PrereqId = prereq ?? "",
        };
    }

    /// <summary>Node by id (default struct if unknown — Id will be null).</summary>
    public static ResearchNodeDef Get(string id) =>
        id != null && ById.TryGetValue(id, out var n) ? n : default;

    public static bool Exists(string id) => id != null && ById.ContainsKey(id);

    /// <summary>Every node, in table order.</summary>
    public static IReadOnlyList<ResearchNodeDef> All => AllList;

    /// <summary>Nodes on one tab, in table order (UI renders these per selected tab).</summary>
    public static List<ResearchNodeDef> ByTab(ResearchTab tab)
    {
        var list = new List<ResearchNodeDef>();
        foreach (var n in AllList) if (n.Tab == tab) list.Add(n);
        return list;
    }
}
