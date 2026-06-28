using UnityEngine;

/// <summary>
/// Data record for a single battlefield unit. Plain class — safe to hold by
/// reference across the battle boundary. HP changes written by BattleUnit are
/// automatically reflected in the army / garrison collection that owns the same object.
///
/// R4 — extended 2→6 unit types with per-type stats, Food/Gold upkeep, and a 6×6
/// rock-paper-scissors CounterMult table (applied at damage time in BattleUnit).
/// </summary>
[System.Serializable]
public class UnitData : IUnitView
{
    // R4 — order is load-bearing: it indexes the CounterMult table below.
    public enum UnitType { Swordsman, Spearman, Archer, Knight, Siege, Mage }

    // ── IUnitView (render-free seam for RealmSim). CurrentHP setter is LIVE: heals
    // applied through the interface write straight back to this shared record.
    UnitType IUnitView.Type       => Type;
    int      IUnitView.Men        => Men;
    bool     IUnitView.IsAlive    => IsAlive;
    float    IUnitView.UpkeepFood => UpkeepFood;
    float    IUnitView.UpkeepGold => UpkeepGold;
    float    IUnitView.MaxHP      => MaxHP;
    float    IUnitView.CurrentHP  { get => CurrentHP; set => CurrentHP = value; }

    public UnitType Type;

    // R5 — this UnitData IS a regiment of Men soldiers. HP/damage are per-man pools ×Men.
    // Men=1 ⇒ numerically identical to the pre-R5 single-unit. Immutable DURING a battle
    // (attrition is read from CurrentHP via BattleUnit.LiveMen); recomputed after battle.
    public int      Men = 1;

    public float    CurrentHP;
    public float    MaxHP;
    // R5 — effective per-MAN max HP for THIS regiment = HpPerMan(type) × hpMult (rounded).
    // Stored on the instance so LiveMen/attrition honour a unit's hpMult (e.g. 1.3× garrisons).
    // Using the static HpPerMan() directly would mis-count men for any hpMult≠1 and break the
    // Men=1-identical invariant for garrisons. MaxHP == Men × PerManHP, so full-HP LiveMen == Men.
    public float    PerManHP;
    public float    Attack;
    public float    AttackRange;
    public float    AttackCooldown;
    public float    MoveSpeed;       // ARENA move speed (hex-step rate inside a battle) — pathing-independent.

    // R5 — new per-man stats. Defence folds into TakeDamage (was a battle-only mult before);
    // MapMoveSpeed scales overworld travel TIME only (separate from the arena MoveSpeed above —
    // pathing/distance is unchanged). Both default per type from the static helpers below.
    public float    Defence;
    public float    MapMoveSpeed;

    // R4 — per-tick upkeep charged in GameManager.Tick (bodies eat food; elites/machines/mages cost gold).
    public float    UpkeepFood;
    public float    UpkeepGold;

    public bool IsAlive => CurrentHP > 0f;

    /// <param name="hpMult">Scale per-man max-HP by this (>1 = harder enemies / garrisons).</param>
    /// <param name="men">Regiment headcount (≥1). Men=1 ⇒ identical to a pre-R5 single unit.</param>
    public UnitData(UnitType type, float hpMult = 1f, int men = 1)
    {
        Type = type;
        Men  = Mathf.Max(1, men);

        // R5 — per-man combat stats come from the static helpers (single source of truth so the
        // battle math and the per-man scaling can't drift). Arena-only stats (range/cooldown/arena
        // MoveSpeed) + upkeep stay in the switch below.
        Attack       = DmgPerMan(type);
        Defence      = DefPerMan(type);
        MapMoveSpeed = MapSpeed(type);

        switch (type)
        {
            // KEEP shipped values for Swordsman + Archer (R4 spec).
            case UnitType.Swordsman:
                AttackRange = 2.2f; AttackCooldown = 0.85f; MoveSpeed = 3.2f;
                UpkeepFood = 1f; UpkeepGold = 0f;
                break;
            case UnitType.Spearman:
                AttackRange = 2.5f; AttackCooldown = 1.0f; MoveSpeed = 2.8f;
                UpkeepFood = 1f; UpkeepGold = 0f;
                break;
            case UnitType.Archer:
                AttackRange = 8.5f; AttackCooldown = 1.3f; MoveSpeed = 2.5f;
                UpkeepFood = 1f; UpkeepGold = 1f;
                break;
            case UnitType.Knight:
                AttackRange = 2.2f; AttackCooldown = 0.8f; MoveSpeed = 5.0f;
                UpkeepFood = 2f; UpkeepGold = 2f;
                break;
            case UnitType.Siege:
                AttackRange = 10f; AttackCooldown = 2.5f; MoveSpeed = 1.5f;
                UpkeepFood = 0f; UpkeepGold = 3f;
                break;
            default: // Mage
                AttackRange = 7f;  AttackCooldown = 2.0f; MoveSpeed = 2.5f;
                UpkeepFood = 0f; UpkeepGold = 3f;
                break;
        }
        // Regiment HP pool = Men × per-man HP (per-man HP already folds hpMult). At Men=1 this
        // == Mathf.Round(HpPerMan×hpMult) == today's per-unit MaxHP, so behaviour is identical.
        PerManHP  = Mathf.Round(HpPerMan(type) * hpMult);
        MaxHP     = Men * PerManHP;
        CurrentHP = MaxHP;
    }

    // ── R5 per-MAN base stats (Heroes-III stacks: regiment pool = Men × per-man) ─────────────
    // HpPerMan / DmgPerMan are EXACTLY the current per-unit MaxHP / Attack (so Men=1 is identical
    // to today). Defence/MapSpeed are new (⟨calibrate⟩ first-pass defaults).

    /// <summary>Per-man max HP (current per-unit MaxHP per type, pre-hpMult).</summary>
    public static float HpPerMan(UnitType t)
    {
        switch (t)
        {
            case UnitType.Swordsman: return 150f;
            case UnitType.Spearman:  return 170f;
            case UnitType.Archer:    return 90f;
            case UnitType.Knight:    return 130f;
            case UnitType.Siege:     return 120f;
            default:                 return 70f;   // Mage
        }
    }

    /// <summary>Per-man attack damage (current per-unit Attack per type).</summary>
    public static float DmgPerMan(UnitType t)
    {
        switch (t)
        {
            case UnitType.Swordsman: return 25f;
            case UnitType.Spearman:  return 20f;
            case UnitType.Archer:    return 35f;
            case UnitType.Knight:    return 45f;
            case UnitType.Siege:     return 70f;
            default:                 return 50f;   // Mage
        }
    }

    /// <summary>Per-man defence (⟨calibrate⟩) — folded into TakeDamage as dmg ×= 100/(100+Def).</summary>
    public static float DefPerMan(UnitType t)
    {
        switch (t)
        {
            case UnitType.Swordsman: return 8f;
            case UnitType.Spearman:  return 12f;
            case UnitType.Archer:    return 4f;
            case UnitType.Knight:    return 6f;
            case UnitType.Siege:     return 4f;
            default:                 return 3f;    // Mage
        }
    }

    /// <summary>Overworld map-move speed multiplier (⟨calibrate⟩) — scales travel TIME, not pathing.</summary>
    public static float MapSpeed(UnitType t)
    {
        switch (t)
        {
            case UnitType.Swordsman: return 1.0f;
            case UnitType.Spearman:  return 0.9f;
            case UnitType.Archer:    return 1.0f;
            case UnitType.Knight:    return 1.4f;
            case UnitType.Siege:     return 0.6f;
            default:                 return 1.0f;  // Mage
        }
    }

    // R4 — 6×6 RPS table [attacker, defender]: strong 1.5, weak 0.66, neutral 1.0.
    //                 Sword  Spear  Archer Knight Siege  Mage
    static readonly float[,] _counter =
    {
        /* Sword  */ { 1.0f, 1.5f, 0.66f, 0.66f, 0.66f, 1.0f  },
        /* Spear  */ { 0.66f,1.0f, 0.66f, 1.5f,  1.0f,  0.66f },
        /* Archer */ { 1.0f, 1.5f, 1.0f,  0.66f, 1.5f,  1.0f  },
        /* Knight */ { 1.0f, 0.66f,1.5f,  1.0f,  1.5f,  1.5f  },
        /* Siege  */ { 1.5f, 1.5f, 0.66f, 0.66f, 1.0f,  1.0f  },
        /* Mage   */ { 1.5f, 1.5f, 1.0f,  0.66f, 1.0f,  1.0f  },
    };

    /// <summary>R4 — outgoing-damage multiplier for <paramref name="attacker"/> hitting <paramref name="target"/>.</summary>
    public static float CounterMult(UnitType attacker, UnitType target) => _counter[(int)attacker, (int)target];
}
