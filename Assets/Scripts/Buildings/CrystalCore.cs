using UnityEngine;

[RequireComponent(typeof(Building))]
public class CrystalCore : MonoBehaviour
{
    private Building building;
    private bool gameOverNotified = false;

    private void Awake()
    {
        building = GetComponent<Building>();
    }

    private void OnDestroy()
    {
        if (gameOverNotified || building == null || GameManager.instance == null)
            return;

        gameOverNotified = true;
        GameManager.instance.NotifyCrystalDestroyed(building.buildingStats.buildingTeam);
    }
}
