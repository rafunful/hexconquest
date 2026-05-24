using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Attached to the invisible SphereCollider child of each army root.
/// Routes mouse clicks to GameManager.SelectArmy(armyIndex).
/// </summary>
public class ArmyClickHandler : MonoBehaviour
{
    private int _armyIndex;

    public void Init(int armyIndex) => _armyIndex = armyIndex;

    void OnMouseDown()
    {
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
        GameManager.Instance?.SelectArmy(_armyIndex);
    }
}
