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
    public static List<UnitData> AttackerUnits;   // same refs as army.Units
    public static List<UnitData> DefenderUnits;   // same refs as group.Garrison
    public static TerritoryGroup TargetGroup;

    // Written by BattleManager when combat resolves
    public static bool AttackerWon;

    // Overworld topology for the arena layout
    public static List<HexTile> AttackerBorderHexes;  // owned hexes touching target group
    public static List<HexTile> DefenderBorderHexes;  // target hexes touching owned territory
    public static List<HexTile> AttackerAllHexes;     // all hexes in attacking territory
    public static List<HexTile> DefenderAllHexes;     // all hexes in defending territory
    public static Vector3       AttackDirection;       // normalised XZ: attacker → defender

    public static void Reset()
    {
        AttackerArmyIndex   = 0;
        AttackerUnits       = null;
        DefenderUnits       = null;
        TargetGroup         = null;
        AttackerWon         = false;
        AttackerBorderHexes = null;
        DefenderBorderHexes = null;
        AttackerAllHexes    = null;
        DefenderAllHexes    = null;
        AttackDirection     = Vector3.forward;
    }
}
