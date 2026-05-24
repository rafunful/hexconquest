using UnityEngine;

/// <summary>
/// Data record for a single battlefield unit (Swordsman or Archer).
/// Plain class — safe to hold by reference across the battle boundary.
/// HP changes written by BattleUnit are automatically reflected in the
/// army / garrison collection that owns the same object.
/// </summary>
[System.Serializable]
public class UnitData
{
    public enum UnitType { Swordsman, Archer }

    public UnitType Type;
    public float    CurrentHP;
    public float    MaxHP;
    public float    Attack;
    public float    AttackRange;
    public float    AttackCooldown;
    public float    MoveSpeed;

    public bool IsAlive => CurrentHP > 0f;

    /// <param name="hpMult">Scale max-HP by this (>1 = harder enemies).</param>
    public UnitData(UnitType type, float hpMult = 1f)
    {
        Type = type;
        switch (type)
        {
            case UnitType.Swordsman:
                MaxHP          = Mathf.Round(150f * hpMult);
                Attack         = 25f;
                AttackRange    = 2.2f;
                AttackCooldown = 0.85f;
                MoveSpeed      = 3.2f;
                break;
            default: // Archer
                MaxHP          = Mathf.Round(90f * hpMult);
                Attack         = 35f;
                AttackRange    = 8.5f;
                AttackCooldown = 1.3f;
                MoveSpeed      = 2.5f;
                break;
        }
        CurrentHP = MaxHP;
    }
}
