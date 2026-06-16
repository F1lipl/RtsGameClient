using UnityEngine;

[RequireComponent(typeof(Building))]
public class Barracks : MonoBehaviour
{
    [SerializeField] private GameObject unitPrefab;
    [SerializeField] private bool useUnitPrefabCost = true;
    [SerializeField] private ResourceCost unitCost;
    [SerializeField] private float spawnOffset = 4f;
    [SerializeField] private float walkOffsetMin = 1.5f;
    [SerializeField] private float walkOffsetMax = 4f;

    private Building building;

    private void Awake()
    {
        building = GetComponent<Building>();
    }

    private void Start()
    {
        if (unitPrefab == null)
            unitPrefab = GetDefaultUnitPrefab();

        if (useUnitPrefabCost)
            LoadUnitCostFromPrefab();
    }

    public void TrainUnit()
    {
        if (building.buildingStats.buildingTeam != Team.PLAYER)
        {
            Debug.LogWarning("Cannot train units from enemy barracks: " + gameObject.name);
            return;
        }

        SpawnUnit(true);
    }

    public GameObject SpawnUnit(bool spendResources)
    {
        if (unitPrefab == null)
        {
            Debug.LogError("Barracks " + gameObject + " has no unit prefab assigned.");
            return null;
        }

        Unit unitPrefabScript = unitPrefab.GetComponent<Unit>();
        if (unitPrefabScript == null)
        {
            Debug.LogError("Barracks unit prefab doesn't have Unit script attached.");
            return null;
        }

        if (unitPrefabScript.unitStats.unitTeam != building.buildingStats.buildingTeam)
        {
            Debug.LogError("Barracks " + gameObject.name + " team " + building.buildingStats.buildingTeam +
                " cannot train unit prefab team " + unitPrefabScript.unitStats.unitTeam + ".");
            return null;
        }

        if (spendResources && !ResourceManager.instance.UseResources(unitCost))
            return null;

        Vector3 spawnPosition = transform.position + transform.forward * spawnOffset;
        GameObject spawnedUnit = Instantiate(unitPrefab, spawnPosition, Quaternion.identity, PrefabManager.instance.unitsTransformParentGO.transform);

        Unit unit = spawnedUnit.GetComponent<Unit>();
        if (unit != null)
            unit.MoveToLocation(spawnedUnit.transform.position + transform.forward * Random.Range(walkOffsetMin, walkOffsetMax));

        return spawnedUnit;
    }

    public ResourceCost GetUnitCost()
    {
        return unitCost;
    }

    private GameObject GetDefaultUnitPrefab()
    {
        if (building.buildingStats.buildingTeam == Team.PLAYER)
            return PrefabManager.instance.villagerPlayerPrefab;

        return PrefabManager.instance.villagerEnemyPrefab;
    }

    private void LoadUnitCostFromPrefab()
    {
        Unit unit = unitPrefab.GetComponent<Unit>();
        if (unit != null)
            unitCost = unit.unitStats.unitCost;
        else
            Debug.LogError("Barracks unit prefab doesn't have Unit script attached.");
    }
}
