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
public class UnitData
{
    // R4 — order is load-bearing: it indexes the CounterMult table below.
    public enum UnitType { Swordsman, Spearman, Archer, Knight, Siege, Mage }

    public UnitType Type;
    public float    CurrentHP;
    public float    MaxHP;
    public float    Attack;
    public float    AttackRange;
    public float    AttackCooldown;
    public float    MoveSpeed;

    // R4 — per-tick upkeep charged in GameManager.Tick (bodies eat food; elites/machines/mages cost gold).
    public float    UpkeepFood;
    public float    UpkeepGold;

    public bool IsAlive => CurrentHP > 0f;

    /// <param name="hpMult">Scale max-HP by this (>1 = harder enemies).</param>
    public UnitData(UnitType type, float hpMult = 1f)
    {
        Type = type;
        switch (type)
        {
            // KEEP shipped values for Swordsman + Archer (R4 spec).
            case UnitType.Swordsman:
                MaxHP = 150f; Attack = 25f; AttackRange = 2.2f; AttackCooldown = 0.85f; MoveSpeed = 3.2f;
                UpkeepFood = 1f; UpkeepGold = 0f;
                break;
            case UnitType.Spearman:
                MaxHP = 170f; Attack = 20f; AttackRange = 2.5f; AttackCooldown = 1.0f; MoveSpeed = 2.8f;
                UpkeepFood = 1f; UpkeepGold = 0f;
                break;
            case UnitType.Archer:
                MaxHP = 90f;  Attack = 35f; AttackRange = 8.5f; AttackCooldown = 1.3f; MoveSpeed = 2.5f;
                UpkeepFood = 1f; UpkeepGold = 1f;
                break;
            case UnitType.Knight:
                MaxHP = 130f; Attack = 45f; AttackRange = 2.2f; AttackCooldown = 0.8f; MoveSpeed = 5.0f;
                UpkeepFood = 2f; UpkeepGold = 2f;
                break;
            case UnitType.Siege:
                MaxHP = 120f; Attack = 70f; AttackRange = 10f; AttackCooldown = 2.5f; MoveSpeed = 1.5f;
                UpkeepFood = 0f; UpkeepGold = 3f;
                break;
            default: // Mage
                MaxHP = 70f;  Attack = 50f; AttackRange = 7f;  AttackCooldown = 2.0f; MoveSpeed = 2.5f;
                UpkeepFood = 0f; UpkeepGold = 3f;
                break;
        }
        MaxHP     = Mathf.Round(MaxHP * hpMult);
        CurrentHP = MaxHP;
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
