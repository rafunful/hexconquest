using System.Collections.Generic;
using UnityEngine;   // Mathf only — headless-safe; no other UnityEngine runtime types here.

/// <summary>
/// Render-free realm ECONOMY simulation, lifted verbatim out of GameManager. Owns the kingdom's
/// resource + population state and runs ONE discrete economy step per <see cref="Tick"/> (the 5s
/// cadence stays in GameManager.IncomeCoroutine). It reads the live world/army state through an
/// <see cref="IRealmQuery"/> seam, so it carries no render/MonoBehaviour dependency.
///
/// Behaviour is byte-identical to the old in-GameManager economy (see docs/P1_DESIGN_economy.md).
/// </summary>
public class RealmSim
{
    // ── Capacity constants (lifted from GameManager) ───────────────────────────
    public const int   ARMY_CAP_BASE = 12;
    const        int   MIN_CORE_POP  = 1;
    const        float GROWTH = 0.05f, EMIGRATE = 0.10f;

    readonly IRealmQuery _q;

    // ── Resources ──────────────────────────────────────────────────────────────
    // R6 — Metal is the 6th resource (Mine extractor). It is NOT carried by the 5-arg ResourcesChanged
    // event (kept stable for UIManager); GameManager exposes it as gm.Metal and the UI reads it on the
    // refresh the 5-arg event still triggers each tick.
    public int Food, Wood, Stone, Gold, Mana, Metal;

    // ── R5 research hook — per-resource production multiplier (ONE-WAY: GameManager sets these from
    // CompleteResearch; the sim never calls back). Index order matches Tick: Food,Wood,Stone,Gold,Mana,
    // Metal. Defaults 1.0 → byte-identical economy until an Economy ProdPercent node fires. ──
    public readonly float[] ProdMult = { 1f, 1f, 1f, 1f, 1f, 1f };

    // ── R5 Stage 2 research hook — flat road GOLD income per tick (ONE-WAY: GameManager sets this from
    // CompleteResearch when a Roads node finishes). Default 0 → byte-identical economy until roads exist. ──
    public int RoadGoldBonus;

    // ── Population / military capacity ──────────────────────────────────────────
    public int People, PopCap;
    public int ArmyCap = ARMY_CAP_BASE;
    public int MagePop;
    public int StarvingKeeps;

    // ── Derived (identical formulas to the old GameManager getters) ─────────────
    public int MagePopUsed     => _q.LivingMageCount();
    public int TotalPopulation => People + _q.LivingHumanCount();
    // R5 — HARD cap on total fielded soldiers (men): 8% of total population. Replaces the old
    // min(ArmyCap, 10%) recruit limiter. ArmyCap is still COMPUTED below (economy/UI/ArmyCapBonus)
    // but no longer gates recruiting. MaxRaisable kept as an alias so existing readers don't break.
    public int MobilizableMen  => Mathf.FloorToInt(TotalPopulation * 0.08f);
    public int MaxRaisable     => MobilizableMen;

    // ── Events — GameManager forwards these to its own OnResourcesChanged / OnPopulationChanged ──
    public event System.Action<int, int, int, int, int> ResourcesChanged;  // food, wood, stone, gold, mana
    public event System.Action<int, int, int>           PopulationChanged; // people, popCap, armyCap

    public RealmSim(IRealmQuery query) { _q = query; }

    // ── Economy: occupancy-scaled income / population tick (every 5s) ───────────

    static int RoundUp(float x) => Mathf.FloorToInt(x + 0.5f);   // round-half-up (audit M3)

    // R6 — Σ MetalPerTick of a tile's BUILT plot structures (Mine). Mirrors HexTile.SumStructure* but
    // lives here because Metal post-dates that helper set; iterates the fixed 7 plots via the render-free
    // IRealmTile.GetSlot seam (HexTile.SLOT_COUNT == 7).
    static int SumStructureMetal(IRealmTile m)
    {
        int sum = 0;
        for (int i = 0; i < 7; i++)
        {
            var s = m.GetSlot(i);
            if (s == null || s.State != SlotState.Built) continue;
            sum += StructureCatalog.Get(s.Kind, s.Level).MetalPerTick;
        }
        return sum;
    }

    // Aggregated realm economy for one evaluation. Settlement income/housing/upkeep are
    // pre-workforce. activeUpkeep/armyCapBonus already exclude Keeps deactivated by the B1
    // pass; that pass also marks HexTile.SettleStarving. (Resource-tile harvest removed in R0;
    // extractors restore Food/Wood/Stone income in R3.)
    struct RealmAgg
    {
        public int BaseFood, BaseGold, BaseStone, Housing, ArmyCapBonus, ActiveUpkeep, Starving;
        public int BaseMetal;  // R6 — Σ settlement Metal/tick (0 today; mirrors BaseStone, occupancy-scaled)
        public int People;     // R1 — Σ per-settlement population over owned built settlements
        public int BaseMana;   // R2 — Σ building Mana/tick (applied FLAT in Tick, not pop-driven)
        // R3 — Σ plot-structure yields (extractors). FLAT — applied AFTER occupancy in Tick.
        public int FlatFood, FlatWood, FlatStone, FlatMana;
        public int FlatMetal;  // R6 — Σ Mine plot-structure Metal/tick (FLAT, like FlatStone)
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
        var keepTiles = new List<IRealmTile>();
        var keepUpk   = new List<int>();
        var keepCap   = new List<int>();

        foreach (var m in _q.OwnedTiles())
        {
            if (m.SettleState != SlotState.Built) continue;
            var s = Settlements.Get(m.Settle, m.SettleTier);
            a.BaseFood  += s.FoodIncome;
            a.BaseGold  += s.GoldIncome;
            a.BaseStone += s.StoneIncome;   // 0 for all non-Mine trees
            a.BaseMetal += s.MetalIncome;   // R6 — 0 for all settlement trees today (Mine plot yields Metal)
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

        // R3 — second walk over ALL owned hexes: fold built PLOT structures (extractors / villages).
        // Yields are FLAT (added post-occupancy in Tick); Village Housing raises the realm cap.
        // Settlement hexes carry no plot structures, but guard anyway (BuiltStructureCount==0 skips).
        foreach (var m in _q.OwnedTiles())
        {
            if (m.HasSettlement || m.BuiltStructureCount == 0) continue;
            a.FlatFood  += m.SumStructureFood();
            a.FlatWood  += m.SumStructureWood();
            a.FlatStone += m.SumStructureStone();   // R6 — now Quarry only (Mine moved to Metal)
            a.FlatMana  += m.SumStructureMana();
            a.FlatMetal += SumStructureMetal(m);    // R6 — Mine plot yields

            a.Housing   += m.SumStructureHousing();   // Village capacity (occupancy denom + PopCap)
            a.People    += m.SettlePopulation;        // R3 — village-hex pop pool counts toward People
                                                      // (balances the Housing above so Villages help, not throttle)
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
    public void Tick()
    {
        var a = AggregateRealm(mark: true);
        StarvingKeeps = a.Starving;

        // occupancy (guard housing<=0 — no div-by-zero)
        float occupancy = (a.Housing <= 0) ? 0f : Mathf.Clamp01(People / (float)a.Housing);

        // production (round-half-up). Wood has no source in R0 (extractors restore it in R3).
        // R5 — each line is scaled by ProdMult[r] (default 1.0 → unchanged until research raises it).
        Food  += RoundUp(a.BaseFood  * occupancy * ProdMult[0]);
        Gold  += RoundUp(a.BaseGold  * occupancy * ProdMult[3]);
        Stone += RoundUp(a.BaseStone * occupancy * ProdMult[2]);   // Mine stone (settlement income)
        Metal += RoundUp(a.BaseMetal * occupancy * ProdMult[5]);   // R6 — settlement Metal (0 today), occupancy-scaled

        // R5 — army upkeep scales with MEN: each regiment costs Men × per-man Food/Gold upkeep.
        int armyFood = 0, armyGold = 0;
        var armies = _q.Armies();
        for (int ai = 0; ai < armies.Count; ai++)
        {
            var ar = armies[ai]; if (ar == null) continue;
            foreach (var u in ar.Units)
            {
                if (!u.IsAlive) continue;
                armyFood += Mathf.RoundToInt(u.Men * u.UpkeepFood);
                armyGold += Mathf.RoundToInt(u.Men * u.UpkeepGold);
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

        Mana += RoundUp(a.BaseMana * ProdMult[4]);   // R2 — Shrine/Library mana is flat (not pop-driven), pre-clamp

        // R3 — plot-extractor yields are FLAT (NOT occupancy-scaled): they're worked by realm labor,
        // not a local pop pool. Wood's ONLY source is the Lumberyard (FlatWood). Applied pre-clamp.
        // R5 — also scaled by ProdMult[r] (default 1.0 → identical; RoundUp(int*1.0) == int).
        Food  += RoundUp(a.FlatFood  * ProdMult[0]);
        Wood  += RoundUp(a.FlatWood  * ProdMult[1]);
        Stone += RoundUp(a.FlatStone * ProdMult[2]);
        Mana  += RoundUp(a.FlatMana  * ProdMult[4]);
        Metal += RoundUp(a.FlatMetal * ProdMult[5]);   // R6 — Mine extractor yield (flat, like the others)

        Gold += RoadGoldBonus;   // R5 Stage 2 — flat road trade income (0 until a Roads node is researched)

        Food = Mathf.Max(0, Food); Wood = Mathf.Max(0, Wood);
        Stone = Mathf.Max(0, Stone); Gold = Mathf.Max(0, Gold); Mana = Mathf.Max(0, Mana);
        Metal = Mathf.Max(0, Metal);   // R6 — clamp ≥0 like the other extractor resources

        MagePop = TotalPopulation / 100;   // R4 — mage-pop pool floor(totalPop/100) [R4 fix: total incl soldiers]

        HealStationedArmies();    // R4 — heal idle armies parked on owned built settlements

        ResourcesChanged?.Invoke(Food, Wood, Stone, Gold, Mana);
        PopulationChanged?.Invoke(People, PopCap, ArmyCap);
    }

    /// <summary>R4 — each idle army parked on an owned BUILT settlement heals +12%/tick (+8% with an
    /// Apothecary built on that hex), capped at MaxHP.</summary>
    void HealStationedArmies()
    {
        var armies = _q.Armies();
        for (int i = 0; i < armies.Count; i++)
        {
            var army = armies[i];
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
        foreach (var m in _q.OwnedTiles())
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
        return total;
    }

    /// <summary>Recomputes PopCap/ArmyCap immediately (after found/build/abandon), B1 pass included.
    /// People is re-derived as the Σ of per-settlement pools (capital floor applied first).</summary>
    public void Recompute(bool capitalFounded, IRealmTile castleTile)
    {
        // Capital keeps its MIN_CORE_POP floor even outside the tick (e.g. right after founding).
        if (capitalFounded && castleTile != null && castleTile.SettleState == SlotState.Built)
            castleTile.SetSettlePopulation(Mathf.Max(castleTile.SettlePopulation, MIN_CORE_POP));

        var a = AggregateRealm(mark: true);   // a.People sums the per-settlement pools (post-floor)
        StarvingKeeps = a.Starving;
        PopCap  = a.Housing;
        ArmyCap = ARMY_CAP_BASE + a.ArmyCapBonus;
        People  = a.People;
        MagePop = TotalPopulation / 100;   // R4 — keep mage-pop in sync (total incl soldiers)
        PopulationChanged?.Invoke(People, PopCap, ArmyCap);
    }
}
