using UnityEngine;

/// <summary>
/// Passive tag on the army's SphereCollider child. Click routing is centralised in
/// GameManager.Update's RaycastAll resolver (no per-object OnMouseDown anymore), so
/// this just exposes the army index for the resolver to read.
/// </summary>
public class ArmyClickHandler : MonoBehaviour
{
    private int _armyIndex;
    public int  ArmyIndex => _armyIndex;
    public void Init(int armyIndex) => _armyIndex = armyIndex;
}
