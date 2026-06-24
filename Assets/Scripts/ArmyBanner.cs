using UnityEngine;

/// <summary>
/// Passive tag on a parked army's banner flag collider. When an army stands idle on a
/// settled/capital hex its walking sprite + click-sphere are hidden and it is shown as a
/// clickable banner planted at the hex's FAR (+X/+Z) corner so it never shadows the
/// settlement at the hex centre (see docs/P1_DESIGN_clicks.md). The central RaycastAll
/// resolver in GameManager.Update reads ArmyIndex; there is no OnMouseDown here.
/// </summary>
public class ArmyBanner : MonoBehaviour
{
    private int _armyIndex;
    public int  ArmyIndex => _armyIndex;
    public void Init(int armyIndex) => _armyIndex = armyIndex;
}
