using UnityEngine;

public class Building : MonoBehaviour
{
    public BuildingStats buildingStats;

    private float currentHitPoints;
    private Transform selectedArea = null;
    private bool destroyed = false;

    private void Awake()
    {
        SetInitialHitpoints();

        if (buildingStats.buildingTeam == Team.PLAYER)
        {
            selectedArea = FindChildByName(transform, "Selected");

            if (selectedArea != null)
                selectedArea.gameObject.SetActive(false);
        }
    }

    void Start()
    {
        GameManager.instance.activeBuildings.Add(this);
    }

    private void OnDestroy()
    {
        GameManager.instance.activeBuildings.Remove(this);

        if (SelectionManager.instance.selectedBuilding == this)
            SelectionManager.instance.selectedBuilding = null;
    }

    public void SetSelected(bool isSelected)
    {
        if (buildingStats.buildingTeam != Team.PLAYER)  //For Player Units Only
            return;

        if (selectedArea != null)
            selectedArea.gameObject.SetActive(isSelected);
    }

    private void SetInitialHitpoints()
    {
        currentHitPoints = buildingStats.maxHitPoints;

        if (currentHitPoints <= 0f)
        {
            Debug.LogWarning("Building " + gameObject.name + " has max hitpoints <= 0. Setting current hitpoints to 1 for play mode.");
            currentHitPoints = 1f;
        }
    }

    public void Repair(float amount)
    {
        currentHitPoints += amount;
        currentHitPoints = Mathf.Clamp(currentHitPoints, 0f, buildingStats.maxHitPoints);
    }

    public void TakeDamage(float amount)
    {
        if (destroyed)
            return;

        currentHitPoints -= amount;

        if (currentHitPoints <= 0f)
            Die();
    }

    public void Die()
    {
        if (destroyed)
            return;

        destroyed = true;

        if (SelectionManager.instance != null && SelectionManager.instance.selectedBuilding == this)
            SelectionManager.instance.selectedBuilding = null;

        Destroy(gameObject);
    }

    public bool IsDestroyed()
    {
        return destroyed || currentHitPoints <= 0f;
    }

    public float GetCurrentHitpoints()
    {
        return currentHitPoints;
    }

    public void SetCurrentHitpoints(float newHitpointsValue)
    {
        currentHitPoints = newHitpointsValue;
    }

    private Transform FindChildByName(Transform parent, string childName)
    {
        foreach (Transform child in parent)
        {
            if (child.name == childName)
                return child;

            Transform foundChild = FindChildByName(child, childName);
            if (foundChild != null)
                return foundChild;
        }

        return null;
    }
}
