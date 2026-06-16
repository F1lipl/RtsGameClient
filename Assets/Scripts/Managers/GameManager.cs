using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public enum Team
{
    PLAYER,
    ENEMY1,
    ENEMY2,
    ENEMY3,
    NEUTRAL,
    NONE
}

public class GameManager : MonoBehaviour
{
    public static GameManager instance;

    public Terrain mainTerrain;
    public UnitStats[] unitStatsList;
    public BuildingStats[] buildingStatsList;

    public List<Unit> activeUnits;
    public List<Building> activeBuildings;
    public List<ResourceField> activeResourceFields;
    public List<ResourceDrop> activeResourceDrops;

    public Material playerMaterial;
    public Material enemyMaterial;
    public bool useCrystalVictoryCondition = true;

    [HideInInspector]
    public bool isPaused = false;

    private bool gameOver = false;

    void Awake()
    {
        if (instance == null)
            instance = this;
        else
            Debug.LogError("Another game manager present.");

        foreach (UnitStats unitStats in unitStatsList)
            unitStats.ResetStats();

        foreach (BuildingStats buildingStats in buildingStatsList)
            buildingStats.ResetStats();

        activeUnits = new List<Unit>();
        activeBuildings = new List<Building>();
        activeResourceFields = new List<ResourceField>();
        activeResourceDrops = new List<ResourceDrop>();
    }

    private void Start()
    {
        StartCoroutine(CheckGameEndCo());
    }

    public void PauseGameState()
    {
        isPaused = true;
        Time.timeScale = 0f;
    }

    public void UnPauseGameState()
    {
        isPaused = false;
        Time.timeScale = 1f;
    }

    public bool IsPaused()
    {
        return isPaused;
    }

    public void ClearSceneEntities()
    {
        foreach(Unit unit in activeUnits)
            Destroy(unit.gameObject);
        activeUnits.Clear();

        foreach (Building building in activeBuildings)
            Destroy(building.gameObject);
        activeBuildings.Clear();

        foreach (ResourceField resourceField in activeResourceFields)
            Destroy(resourceField.gameObject);
        activeResourceFields.Clear();

        foreach (ResourceDrop resourceDrop in activeResourceDrops)
            Destroy(resourceDrop.gameObject);
        activeResourceDrops.Clear();

        ResourceManager.instance.resourceCamps.Clear();

        SelectionManager.instance.selectedUnits.Clear();
        SelectionManager.instance.selectedBuilding = null;
        SelectionManager.instance.heroSelected = false;
    }

    public void ClearOnlineDynamicEntities()
    {
        foreach (Unit unit in activeUnits)
            if (unit != null)
                Destroy(unit.gameObject);
        activeUnits.Clear();

        foreach (ResourceField resourceField in activeResourceFields)
            if (resourceField != null)
                Destroy(resourceField.gameObject);
        activeResourceFields.Clear();

        foreach (ResourceDrop resourceDrop in activeResourceDrops)
            if (resourceDrop != null)
                Destroy(resourceDrop.gameObject);
        activeResourceDrops.Clear();

        if (SelectionManager.instance != null)
        {
            SelectionManager.instance.selectedUnits.Clear();
            SelectionManager.instance.heroSelected = false;
        }
    }

    public GameObject CheckForActiveObjectAtPosition(Vector3 positionToCheck)
    {
        foreach (Unit unit in activeUnits)
            if(unit.transform.position == positionToCheck)
                return unit.gameObject;

        foreach (Building building in activeBuildings)
        {
            if (building.gameObject.CompareTag("ResourceCamp"))
            {
                ResourceCamp resourceCamp = building.GetComponent<ResourceCamp>();
                if (resourceCamp != null)
                {
                    if (resourceCamp.accessLocation == positionToCheck)
                        return building.gameObject;
                }
                else
                {
                    Debug.LogError("ResourceCamp script missing from " + building.gameObject + " tagged as ResourceCamp");
                    return null;
                }
            }
            else if (building.transform.position == positionToCheck)
                return building.gameObject;
        }

        foreach (ResourceField resourceField in activeResourceFields)
            if (resourceField.transform.position == positionToCheck)
                return resourceField.gameObject;

        foreach (ResourceDrop resourceDrop in activeResourceDrops)
            if (resourceDrop.transform.position == positionToCheck)
                return resourceDrop.gameObject;

        return null;
    }

    public ResourceField GetClosestResourceFieldOfTypeFrom(ResourceRaw type, Vector3 from)
    {
        ResourceField closestResourceField = null;
        float minDistance = 10000f;
        foreach (ResourceField resourseField in activeResourceFields)
        {
            if (resourseField.resourceInfo.resourceRaw == type)
            {
                float distance = Vector3.Distance(resourseField.transform.position, from);
                if (distance < minDistance)
                {
                    closestResourceField = resourseField;
                    minDistance = distance;
                }
            }
        }
        return closestResourceField;
    }

    public Unit GetClosestUnitOfTeamFrom(Team team, Vector3 from)
    {
        Unit closestUnit = null;
        float minDistance = 10000f;
        foreach(Unit unit in activeUnits)
        {
            if(unit.unitStats.unitTeam == team)
            {
                float distance = Vector3.Distance(unit.transform.position, from);
                if(distance < minDistance)
                {
                    closestUnit = unit;
                    minDistance = distance;
                }
            }
        }
        return closestUnit;
    }

    private int GetNumberOfUnitsOfTeam(Team team)
    {
        int units = 0;
        foreach (Unit unit in activeUnits)
            if (unit.unitStats.unitTeam == team)
                units++;
        return units;
    }

    private IEnumerator CheckGameEndCo()
    {
        if (BattleNetMode.IsOnline)
            yield break; // 联机模式: 胜负由服务器判定 (GameOverNtf), 不跑本地检测

        yield return new WaitForSeconds(1f); // the end condition is checked every second

        if (SaveLoadSystem.instance.IsLoadingSaveFile())
        {
            StartCoroutine(CheckGameEndCo());
            yield break;
        }

        int playerUnits = GetNumberOfUnitsOfTeam(Team.PLAYER);
        int enemyUnits = GetNumberOfUnitsOfTeam(Team.ENEMY1) + GetNumberOfUnitsOfTeam(Team.ENEMY2) + GetNumberOfUnitsOfTeam(Team.ENEMY3);

        if (useCrystalVictoryCondition && HasAnyCrystalCore())
        {
            if (!HasLivingCrystalCore(Team.PLAYER))
                StartCoroutine(GameOver(false));
            else if (!HasAnyLivingEnemyCrystalCore())
                StartCoroutine(GameOver(true));
            else
                StartCoroutine(CheckGameEndCo());

            yield break;
        }

        if (playerUnits == 0)
            StartCoroutine(GameOver(false)); // level finished - enemy win
        else if (enemyUnits == 0)
            StartCoroutine(GameOver(true)); // level finished - player win
        else
            StartCoroutine(CheckGameEndCo()); // level not finished, keep checking
    }

    private bool HasAnyCrystalCore()
    {
        foreach (Building building in activeBuildings)
            if (building != null && building.GetComponent<CrystalCore>() != null)
                return true;

        return false;
    }

    private bool HasLivingCrystalCore(Team team)
    {
        foreach (Building building in activeBuildings)
        {
            if (building == null)
                continue;

            CrystalCore crystalCore = building.GetComponent<CrystalCore>();
            if (crystalCore != null && building.buildingStats.buildingTeam == team && !building.IsDestroyed())
                return true;
        }

        return false;
    }

    private bool HasAnyLivingEnemyCrystalCore()
    {
        return HasLivingCrystalCore(Team.ENEMY1) || HasLivingCrystalCore(Team.ENEMY2) || HasLivingCrystalCore(Team.ENEMY3);
    }

    public void NotifyCrystalDestroyed(Team destroyedCrystalTeam)
    {
        if (BattleNetMode.IsOnline)
            return; // 联机: 胜负由服务器判定; 清场销毁本地水晶不应触发本地结算

        if (!useCrystalVictoryCondition || gameOver)
            return;

        if (SaveLoadSystem.instance != null && SaveLoadSystem.instance.IsLoadingSaveFile())
            return;

        if (destroyedCrystalTeam == Team.PLAYER)
            StartCoroutine(GameOver(false));
        else if (destroyedCrystalTeam == Team.ENEMY1 || destroyedCrystalTeam == Team.ENEMY2 || destroyedCrystalTeam == Team.ENEMY3)
            StartCoroutine(GameOver(true));
    }

    public void TriggerGameOver(bool playerWin)
    {
        StartCoroutine(GameOver(playerWin));
    }

    private IEnumerator GameOver(bool playerWin)
    {
        if (BattleNetMode.IsOnline)
            yield break; // 联机: 本地不触发胜负 (兜底), 一切以服务器 GameOverNtf 为准

        if (gameOver)
            yield break;

        gameOver = true;

        yield return new WaitForSeconds(1f);

        Debug.Log("Game Over" + (playerWin ? " Player wins!" : " Enemy wins!"));

        UIManager.instance.GameOverUI(playerWin);
    }
}
