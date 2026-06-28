using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Static blackboard for passing data into and out of the auto-battle.
/// Because unit lists hold the SAME UnitData objects as the source army /
/// garrison, HP changes during battle are automatically visible in the
/// source collections once the battle ends.
/// </summary>
public static class BattleContext
{
    public static int            AttackerArmyIndex;
    public static List<UnitData> AttackerUnits;   // same refs as army.Units — write-back source-of-truth
    public static List<UnitData> DefenderUnits;   // same refs as group.Garrison — write-back source-of-truth
    public static TerritoryGroup TargetGroup;

    // R5 — EPHEMERAL battlefield sprites (≤10/side, dynamic capacity). NOT 1:1 with the stored
    // regiments above: men of each type are re-allocated across ≤10 clone sprites (see
    // GameManager.BuildBattleSprites). These are what BattleManager spawns; casualties are folded
    // back into AttackerUnits/DefenderUnits per-type post-battle (GameManager.ReconcileSurvivors).
    public static List<UnitData> AttackerSprites;
    public static List<UnitData> DefenderSprites;

    // Written by BattleManager when combat resolves
    public static bool AttackerWon;

    // Overworld topology for the arena layout
    public static List<HexTile> AttackerBorderHexes;  // owned hexes touching target group
    public static List<HexTile> DefenderBorderHexes;  // target hexes touching owned territory
    public static List<HexTile> AttackerAllHexes;     // all hexes in attacking territory
    public static List<HexTile> DefenderAllHexes;     // all hexes in defending territory
    public static Vector3       AttackDirection;       // normalised XZ: attacker → defender

    // Building-derived combat modifiers (hex building-management feature).
    // Multipliers (1 = no bonus). Populated in GameManager.LaunchBattle, applied in BattleUnit.
    public static float AttackerAttackMult  = 1f;
    public static float AttackerDefenceMult = 1f;
    public static float DefenderAttackMult  = 1f;   // reserved for future player-vs-player defenders
    public static float DefenderDefenceMult = 1f;
    // STUB: Tower "view enemy armies" — set but unconsumed (no vision system / no AI enemy yet).
    public static bool  AttackerHasVision   = false;

    public static void Reset()
    {
        AttackerArmyIndex   = 0;
        AttackerUnits       = null;
        DefenderUnits       = null;
        AttackerSprites     = null;
        DefenderSprites     = null;
        TargetGroup         = null;
        AttackerWon         = false;
        AttackerBorderHexes = null;
        DefenderBorderHexes = null;
        AttackerAllHexes    = null;
        DefenderAllHexes    = null;
        AttackDirection     = Vector3.forward;
        AttackerAttackMult  = 1f;
        AttackerDefenceMult = 1f;
        DefenderAttackMult  = 1f;
        DefenderDefenceMult = 1f;
        AttackerHasVision   = false;
    }
}
