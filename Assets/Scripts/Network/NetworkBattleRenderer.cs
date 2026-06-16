using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 联机战斗渲染层 (服务器权威 state-sync 的客户端"渲染器")。
///
/// 订阅 NetworkBattleSync 的高层事件, 把服务器实体 (单位/建筑/资源场/掉落物) 实例化成
/// 场景物体: 优先用 PrefabManager 里的美术预制体, 缺失时退化成基础几何体, 保证总能看到东西。
/// 单位位置做插值, 平滑服务器的离散 (20Hz/1Hz) 更新。
///
/// 仅在 BattleNetMode.IsOnline 时真正接管场景: 首次收到服务器数据时清掉本地单机实体、
/// 关掉本地 AI, 之后画面完全由服务器驱动。
/// </summary>
public class NetworkBattleRenderer : MonoBehaviour
{
    public static NetworkBattleRenderer Instance { get; private set; }

    [Header("插值")]
    // 越大越贴近服务器最新位置(拖影越小, 但越接近原始离散更新会更生硬);
    // 越小越平滑但渲染位置滞后越明显。按手感在 12~20 之间调。
    public float positionLerpSpeed = 18f;
    public float rotationLerpSpeed = 18f;

    private NetworkBattleSync sync;
    private PrefabManager prefabManager;
    private Coroutine replayWhenReadyRoutine;
    private bool subscribed;
    private bool localCleared;
    private bool cameraFocused;

    private class UnitView
    {
        public GameObject go;
        public Vector3 targetPos;
        public Quaternion targetRot;
        public Animator animator;
        public HashSet<int> animatorBoolParameters;
        public HashSet<int> animatorTriggerParameters;
        public int lastState = -1; // 上一帧的服务器 state, 用于检测状态切换
        public string currentThingInHand;  // 当前手里激活的子物体名 (工具/资源)
        public int activeCarryBool;         // 当前激活的搬运动画 bool 的 hash (0=无)
        public int lastCarriedAmount;
        public Rts.V1.ResourceRaw lastCarriedRaw;
    }

    private static readonly int IsMovingParameter = Animator.StringToHash("isMoving");
    private static readonly int WorkingParameter = Animator.StringToHash("working");
    private static readonly int IsFightingParameter = Animator.StringToHash("isFighting");
    private static readonly int IsDeadParameter = Animator.StringToHash("isDead");
    private static readonly int WalkingParameter = Animator.StringToHash("walking");
    private static readonly int SprintingParameter = Animator.StringToHash("sprinting");
    private static readonly int InstantParameter = Animator.StringToHash("instant");
    // 按资源类型的采集动作触发器
    private static readonly int CuttingTrigger = Animator.StringToHash("cutting");   // 木
    private static readonly int MiningTrigger = Animator.StringToHash("mining");     // 金
    private static readonly int GatheringTrigger = Animator.StringToHash("gathering"); // 浆果
    private static readonly int FarmingTrigger = Animator.StringToHash("farming");   // 农场
    private static readonly int AttackTrigger = Animator.StringToHash("attack");
    private static readonly int DeathTrigger = Animator.StringToHash("death");
    private static readonly int DeathTypeParameter = Animator.StringToHash("deathType");
    private const int NetworkVillagerCarryCapacity = 10;

    [Tooltip("死亡动画播放时长(秒), 之后销毁单位视图")]
    public float deathAnimationDuration = 3f;

    private readonly Dictionary<ulong, UnitView> unitViews = new Dictionary<ulong, UnitView>();
    private readonly Dictionary<ulong, GameObject> buildingViews = new Dictionary<ulong, GameObject>();
    private readonly Dictionary<ulong, bool> buildingIsConstruction = new Dictionary<ulong, bool>();
    private readonly Dictionary<ulong, GameObject> fieldViews = new Dictionary<ulong, GameObject>();
    private readonly Dictionary<ulong, GameObject> dropViews = new Dictionary<ulong, GameObject>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance != null)
            return;
        GameObject go = new GameObject("NetworkBattleRenderer");
        go.AddComponent<NetworkBattleRenderer>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        TrySubscribe();
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        Unsubscribe();
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    private void Update()
    {
        if (!subscribed)
            TrySubscribe();

        // 单位位置/朝向插值
        float t = Time.deltaTime;
        foreach (var kv in unitViews)
        {
            var v = kv.Value;
            if (v.go == null)
                continue;
            v.go.transform.position = Vector3.Lerp(v.go.transform.position, v.targetPos, positionLerpSpeed * t);
            v.go.transform.rotation = Quaternion.Slerp(v.go.transform.rotation, v.targetRot, rotationLerpSpeed * t);
        }
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // 旧场景的视图物体已随场景销毁, 这里清掉悬空引用。
        unitViews.Clear();
        buildingViews.Clear();
        buildingIsConstruction.Clear();
        fieldViews.Clear();
        dropViews.Clear();
        prefabManager = null;
        localCleared = false;
        cameraFocused = false;

        // 立即用已知的权威状态重建实体 (否则要等下一帧全量快照, 进场会先空一下)
        if (replayWhenReadyRoutine != null)
            StopCoroutine(replayWhenReadyRoutine);
        replayWhenReadyRoutine = null;

        if (BattleNetMode.IsOnline && scene.name == "Main")
            replayWhenReadyRoutine = StartCoroutine(ReplayWhenSceneReady());
    }

    private IEnumerator ReplayWhenSceneReady()
    {
        for (int frame = 0; frame < 120; frame++)
        {
            yield return null;
            if (!BattleNetMode.IsOnline || SceneManager.GetActiveScene().name != "Main")
                yield break;

            if (!IsBattleSceneReady())
                continue;

            if (sync == null)
                sync = NetworkBattleSync.Instance;
            if (sync != null)
                sync.ReplayState();

            replayWhenReadyRoutine = null;
            yield break;
        }

        replayWhenReadyRoutine = null;
        Debug.LogError("[NetRender] Main scene dependencies were not ready; network state was not replayed.");
    }

    private bool IsBattleSceneReady()
    {
        Scene scene = SceneManager.GetActiveScene();
        return BattleNetMode.IsOnline && scene.isLoaded && scene.name == "Main" &&
               GameManager.instance != null && ResolvePrefabManager() != null;
    }

    private PrefabManager ResolvePrefabManager()
    {
        if (prefabManager != null)
            return prefabManager;

        if (PrefabManager.instance != null)
            prefabManager = PrefabManager.instance;
        else
            prefabManager = Object.FindObjectOfType<PrefabManager>();

        return prefabManager;
    }

    private void TrySubscribe()
    {
        if (subscribed)
            return;
        sync = NetworkBattleSync.Instance;
        if (sync == null)
            return;

        sync.UnitSpawnedOrUpdated += OnUnit;
        sync.UnitDespawned += OnUnitDespawn;
        sync.BuildingSpawnedOrUpdated += OnBuilding;
        sync.BuildingDespawned += OnBuildingDespawn;
        sync.FieldSpawnedOrUpdated += OnField;
        sync.FieldDespawned += OnFieldDespawn;
        sync.DropSpawnedOrUpdated += OnDrop;
        sync.DropDespawned += OnDropDespawn;
        sync.ResourcesUpdated += OnResourcesUpdated;
        sync.BattleEnded += OnBattleEnded;
        subscribed = true;
    }

    private void Unsubscribe()
    {
        if (!subscribed || sync == null)
            return;
        sync.UnitSpawnedOrUpdated -= OnUnit;
        sync.UnitDespawned -= OnUnitDespawn;
        sync.BuildingSpawnedOrUpdated -= OnBuilding;
        sync.BuildingDespawned -= OnBuildingDespawn;
        sync.FieldSpawnedOrUpdated -= OnField;
        sync.FieldDespawned -= OnFieldDespawn;
        sync.DropSpawnedOrUpdated -= OnDrop;
        sync.DropDespawned -= OnDropDespawn;
        sync.ResourcesUpdated -= OnResourcesUpdated;
        sync.BattleEnded -= OnBattleEnded;
        subscribed = false;
    }

    // 首次收到服务器数据时, 把本地单机世界清掉, 让服务器接管
    private void ClearLocalWorldIfNeeded()
    {
        if (localCleared || !BattleNetMode.IsOnline)
            return;
        localCleared = true;

        try
        {
            if (AIManager.instance != null)
            {
                AIManager.instance.StopAllCoroutines();
                AIManager.instance.enabled = false;
            }
            if (GameManager.instance != null)
                GameManager.instance.ClearOnlineDynamicEntities();
            DisableOfflineBattleControls();
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("[NetRender] clear local world failed: " + ex.Message);
        }
    }

    // ---- 单位 ----

    private void OnUnit(ulong id, Rts.V1.UnitStateSnapshot u)
    {
        if (!IsBattleSceneReady())
            return;

        ClearLocalWorldIfNeeded();

        Vector3 pos = ToWorld(u.Position);
        Quaternion rot = YawToRot(u.Yaw);

        if (!unitViews.TryGetValue(id, out var view) || view.go == null)
        {
            GameObject prefab = UnitPrefab(u.Team);
            GameObject go = CreateView(prefab, PrimitiveType.Capsule, TeamColor(u.Team),
                                       pos, rot, new Vector3(1f, 1f, 1f),
                                       id, Rts.V1.EntityType.EntityUnit, (int)u.Team);
            Animator animator = go.GetComponentInChildren<Animator>(true);
            view = new UnitView
            {
                go = go,
                targetPos = pos,
                targetRot = rot,
                animator = animator,
                animatorBoolParameters = CollectBoolParameters(animator),
                animatorTriggerParameters = CollectTriggerParameters(animator)
            };
            HideAllHandObjects(view);
            unitViews[id] = view;

            if (!cameraFocused && ((int)u.Team) == BattleNetMode.LocalTeam &&
                CameraController.instance != null)
            {
                CameraController.instance.MoveCameraToPosition(pos.x, pos.z, true);
                cameraFocused = true;
            }
        }
        else
        {
            view.targetPos = pos;
            view.targetRot = rot;
        }

        ApplyUnitAnimation(view, u);
    }

    private void OnUnitDespawn(ulong id)
    {
        if (!unitViews.TryGetValue(id, out var view))
            return;
        unitViews.Remove(id);
        if (view.go == null)
            return;

        // 不再可被选中/点击
        var ev = view.go.GetComponent<NetEntityView>();
        if (ev != null)
            ev.enabled = false;
        foreach (var col in view.go.GetComponentsInChildren<Collider>())
            col.enabled = false;

        // 播死亡动画再销毁 (否则单位直接凭空消失)
        if (view.animator != null)
        {
            SetThingInHand(view, null);
            SetAnimatorBool(view, IsMovingParameter, false);
            SetAnimatorBool(view, WorkingParameter, false);
            SetAnimatorBool(view, IsFightingParameter, false);
            if (view.animator.parameterCount > 0)
                view.animator.SetInteger(DeathTypeParameter, UnityEngine.Random.Range(0, 3));
            SetAnimatorBool(view, IsDeadParameter, true);
            FireAnimatorTrigger(view, DeathTrigger);
            Destroy(view.go, deathAnimationDuration);
        }
        else
        {
            Destroy(view.go);
        }
    }

    // ---- 建筑 ----

    private void OnBuilding(ulong id, Rts.V1.BuildingStateSnapshot b)
    {
        if (!IsBattleSceneReady())
            return;

        ClearLocalWorldIfNeeded();

        // Bind the authoritative crystal to the matching authored base. This keeps
        // the map art while giving the base the correct server id and team ownership.
        if (b.BuildingType == Rts.V1.BuildingType.BuildingCrystal)
        {
            BindAuthoredBase(id, b);
            return;
        }

        bool construction = b.ConstructedPercent < 100f;
        Vector3 pos = ToWorld(b.Position);
        Quaternion rot = YawToRot(b.Yaw);

        bool exists = buildingViews.TryGetValue(id, out var go) && go != null;
        bool wasConstruction = buildingIsConstruction.TryGetValue(id, out var c) && c;

        // 建造态切换 (施工->完工) 需要换预制体: 销毁重建
        if (exists && wasConstruction != construction)
        {
            Destroy(go);
            exists = false;
        }

        if (!exists)
        {
            GameObject prefab = BuildingPrefab(b.BuildingType, construction);
            float h = b.BuildingType == Rts.V1.BuildingType.BuildingCrystal ? 4f : 3f;
            go = CreateView(prefab, PrimitiveType.Cube, TeamColor(b.Team),
                            pos, rot, new Vector3(3f, h, 3f),
                            id, Rts.V1.EntityType.EntityBuilding, (int)b.Team);
            var bev = go.GetComponent<NetEntityView>();
            if (bev != null)
                bev.BuildingType = b.BuildingType;
            buildingViews[id] = go;
            buildingIsConstruction[id] = construction;
        }
        else
        {
            go.transform.position = pos;
            go.transform.rotation = rot;
            buildingIsConstruction[id] = construction;
        }
    }

    private void OnBuildingDespawn(ulong id)
    {
        if (buildingViews.TryGetValue(id, out var go))
        {
            if (go != null)
                Destroy(go);
            buildingViews.Remove(id);
            buildingIsConstruction.Remove(id);
        }
    }

    // ---- 资源场 ----

    private void OnField(ulong id, Rts.V1.ResourceFieldStateSnapshot f)
    {
        if (!IsBattleSceneReady())
            return;

        ClearLocalWorldIfNeeded();
        if (fieldViews.TryGetValue(id, out var go) && go != null)
            return; // 静态, 已存在
        GameObject prefab = FieldPrefab(f.Raw);
        go = CreateView(prefab, PrimitiveType.Cube, new Color(0.2f, 0.6f, 0.2f),
                        ToWorld(f.Position), YawToRot(f.Yaw), new Vector3(2f, 2f, 2f),
                        id, Rts.V1.EntityType.EntityResourceField, -1);
        fieldViews[id] = go;
    }

    private void OnFieldDespawn(ulong id)
    {
        if (fieldViews.TryGetValue(id, out var go))
        {
            if (go != null)
                Destroy(go);
            fieldViews.Remove(id);
        }
    }

    // ---- 掉落物 ----

    private void OnDrop(ulong id, Rts.V1.ResourceDropStateSnapshot d)
    {
        if (!IsBattleSceneReady())
            return;

        ClearLocalWorldIfNeeded();
        if (dropViews.TryGetValue(id, out var go) && go != null)
            return;
        GameObject prefab = DropPrefab(d.Raw);
        go = CreateView(prefab, PrimitiveType.Sphere, new Color(0.9f, 0.8f, 0.2f),
                        ToWorld(d.Position), Quaternion.identity, new Vector3(0.6f, 0.6f, 0.6f),
                        id, Rts.V1.EntityType.EntityResourceDrop, -1);
        dropViews[id] = go;
    }

    private void OnDropDespawn(ulong id)
    {
        if (dropViews.TryGetValue(id, out var go))
        {
            if (go != null)
                Destroy(go);
            dropViews.Remove(id);
        }
    }

    private void OnResourcesUpdated(ulong uid, Rts.V1.PlayerResources resources)
    {
        if (uid != BattleNetMode.LocalUid || ResourceManager.instance == null)
            return;

        ResourceManager.instance.currentFoodAmount = (int)resources.Food;
        ResourceManager.instance.currentWoodAmount = (int)resources.Wood;
        ResourceManager.instance.currentGoldAmount = (int)resources.Gold;
    }

    private void OnBattleEnded(Rts.V1.Team winner)
    {
        bool win = ((int)winner) == BattleNetMode.LocalTeam;
        if (UIManager.instance != null)
            UIManager.instance.GameOverUI(win);
    }

    // ---- 预制体选择 ----

    private GameObject UnitPrefab(Rts.V1.Team team)
    {
        var pm = ResolvePrefabManager();
        if (pm == null)
            return null;
        return team == Rts.V1.Team.Player ? pm.villagerPlayerPrefab : pm.villagerEnemyPrefab;
    }

    private GameObject BuildingPrefab(Rts.V1.BuildingType type, bool construction)
    {
        var pm = ResolvePrefabManager();
        if (pm == null)
            return null;
        switch (type)
        {
            case Rts.V1.BuildingType.BuildingResourceCamp:
                return construction ? pm.resourceCampConstructionPlayerPrefab : pm.resourceCampPlayerPrefab;
            case Rts.V1.BuildingType.BuildingVillagerInn:
                return construction ? pm.villagerInnConstructionPlayerPrefab : pm.villagerInnPlayerPrefab;
            case Rts.V1.BuildingType.BuildingBarracks:
                return construction ? pm.barracksConstructionPlayerPrefab : pm.barracksPlayerPrefab;
            default:
                return null; // 水晶等无专用预制体 -> 退化几何体
        }
    }

    private GameObject FieldPrefab(Rts.V1.ResourceRaw raw)
    {
        var pm = ResolvePrefabManager();
        if (pm == null)
            return null;
        switch (raw)
        {
            case Rts.V1.ResourceRaw.RawBerries: return pm.berryBushLargePrefab;
            case Rts.V1.ResourceRaw.RawWood: return pm.lumberTreePrefab;
            case Rts.V1.ResourceRaw.RawGold: return pm.goldOreMinePrefab;
            case Rts.V1.ResourceRaw.RawFarm: return pm.farmFieldLargePrefab;
            default: return null;
        }
    }

    private GameObject DropPrefab(Rts.V1.ResourceRaw raw)
    {
        var pm = ResolvePrefabManager();
        if (pm == null)
            return null;
        switch (raw)
        {
            case Rts.V1.ResourceRaw.RawBerries: return pm.berriesDropPrefab;
            case Rts.V1.ResourceRaw.RawWood: return pm.logPileDropPrefab;
            case Rts.V1.ResourceRaw.RawGold: return pm.goldOreDropPrefab;
            case Rts.V1.ResourceRaw.RawFarm: return pm.farmDropPrefab;
            default: return null;
        }
    }

    // ---- 实例化工具 ----

    private GameObject CreateView(GameObject prefab, PrimitiveType fallback, Color fallbackColor,
                                  Vector3 pos, Quaternion rot, Vector3 fallbackScale,
                                  ulong id, Rts.V1.EntityType type, int team)
    {
        GameObject go;
        if (prefab != null)
        {
            go = Instantiate(prefab, pos, rot);
            // 纯视觉化: 关掉预制体自带的游戏逻辑(Unit/Worker/AI 等)和 NavMeshAgent,
            // 否则它们会本地驱动 transform, 跟服务器同步的位置打架。保留模型/动画/碰撞体。
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb != null)
                    mb.enabled = false;
            }
            foreach (var agent in go.GetComponentsInChildren<UnityEngine.AI.NavMeshAgent>(true))
            {
                agent.enabled = false;
            }
        }
        else
        {
            go = GameObject.CreatePrimitive(fallback);
            go.transform.position = pos;
            go.transform.rotation = rot;
            go.transform.localScale = fallbackScale;
            var r = go.GetComponent<Renderer>();
            if (r != null)
                r.material.color = fallbackColor;
        }

        // 确保有碰撞体可被右键射线命中 (资源场/掉落物等美术预制体常常没有)
        EnsureCollider(go);

        // 打标签, 供输入层把点击映射回服务器实体
        var view = go.GetComponent<NetEntityView>();
        if (view == null)
            view = go.AddComponent<NetEntityView>();
        view.Id = id;
        view.EntityType = type;
        view.Team = team;
        return go;
    }

    // 给没有碰撞体的物体补一个包住其渲染范围的 BoxCollider, 否则右键射线打不中它,
    // 采集/捡拾/攻击(含拆基地)指令就发不出去。已有碰撞体则原样保留。
    private static void EnsureCollider(GameObject go)
    {
        if (go.GetComponentInChildren<Collider>() != null)
            return;
        var bc = go.AddComponent<BoxCollider>();
        var rends = go.GetComponentsInChildren<Renderer>();
        if (rends.Length > 0)
        {
            Bounds bounds = rends[0].bounds;
            for (int i = 1; i < rends.Length; i++)
                bounds.Encapsulate(rends[i].bounds);
            bc.center = go.transform.InverseTransformPoint(bounds.center);
            bc.size = bounds.size;
        }
        else
        {
            bc.center = new Vector3(0f, 1f, 0f);
            bc.size = new Vector3(2f, 2f, 2f);
        }
    }

    private bool IsLocal(Rts.V1.Team team)
    {
        return BattleNetMode.LocalTeam >= 0 && ((int)team) == BattleNetMode.LocalTeam;
    }

    private Color TeamColor(Rts.V1.Team team)
    {
        if (team == Rts.V1.Team.Neutral || team == Rts.V1.Team.None)
            return new Color(0.6f, 0.6f, 0.6f);
        return team == Rts.V1.Team.Player
            ? new Color(0.2f, 0.4f, 1f)
            : new Color(1f, 0.25f, 0.2f);
    }

    private static HashSet<int> CollectBoolParameters(Animator animator)
    {
        var result = new HashSet<int>();
        if (animator == null)
            return result;

        foreach (AnimatorControllerParameter parameter in animator.parameters)
            if (parameter.type == AnimatorControllerParameterType.Bool)
                result.Add(parameter.nameHash);
        return result;
    }

    private static HashSet<int> CollectTriggerParameters(Animator animator)
    {
        var result = new HashSet<int>();
        if (animator == null)
            return result;
        foreach (AnimatorControllerParameter parameter in animator.parameters)
            if (parameter.type == AnimatorControllerParameterType.Trigger)
                result.Add(parameter.nameHash);
        return result;
    }

    private static void SetAnimatorBool(UnitView view, int parameter, bool value)
    {
        if (view.animator != null && view.animatorBoolParameters.Contains(parameter))
            view.animator.SetBool(parameter, value);
    }

    private static void FireAnimatorTrigger(UnitView view, int parameter)
    {
        if (view.animator != null && view.animatorTriggerParameters.Contains(parameter))
            view.animator.SetTrigger(parameter);
    }

    private static int WorkTriggerForRaw(Rts.V1.ResourceRaw raw)
    {
        switch (raw)
        {
            case Rts.V1.ResourceRaw.RawWood: return CuttingTrigger;
            case Rts.V1.ResourceRaw.RawGold: return MiningTrigger;
            case Rts.V1.ResourceRaw.RawBerries: return GatheringTrigger;
            case Rts.V1.ResourceRaw.RawFarm: return FarmingTrigger;
            default: return GatheringTrigger;
        }
    }

    private ResourceInfo ResourceInfoFor(Rts.V1.ResourceRaw raw)
    {
        var pm = ResolvePrefabManager();
        if (pm == null)
            return null;
        switch (raw)
        {
            case Rts.V1.ResourceRaw.RawBerries: return pm.berriesInfo;
            case Rts.V1.ResourceRaw.RawWood: return pm.woodInfo;
            case Rts.V1.ResourceRaw.RawGold: return pm.goldInfo;
            case Rts.V1.ResourceRaw.RawFarm: return pm.farmInfo;
            default: return null;
        }
    }

    // 激活工人手里的子物体 (工具/资源), 并隐藏上一个; 模仿单机 Worker.thingInHand
    private static void SetThingInHand(UnitView view, string childName)
    {
        if (view.go == null || string.Equals(view.currentThingInHand, childName))
            return;
        if (!string.IsNullOrEmpty(view.currentThingInHand))
        {
            Transform prev = FindHandObject(view.go.transform, view.currentThingInHand);
            if (prev != null)
                prev.gameObject.SetActive(false);
        }
        view.currentThingInHand = childName;
        if (!string.IsNullOrEmpty(childName))
        {
            Transform t = FindHandObject(view.go.transform, childName);
            if (t != null)
                t.gameObject.SetActive(true);
        }
    }

    private static Transform FindHandObject(Transform root, string pathOrName)
    {
        if (root == null || string.IsNullOrEmpty(pathOrName))
            return null;

        Transform direct = root.Find(pathOrName);
        if (direct != null)
            return direct;

        string leafName = pathOrName;
        int slash = leafName.LastIndexOf('/');
        if (slash >= 0 && slash + 1 < leafName.Length)
            leafName = leafName.Substring(slash + 1);

        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            if (child.name == leafName)
                return child;

        return null;
    }

    private static void AddHandObjectName(HashSet<string> names, string value)
    {
        if (!string.IsNullOrEmpty(value))
            names.Add(value);
    }

    private static void AddResourceHandObjectNames(HashSet<string> names, ResourceInfo info)
    {
        if (info == null)
            return;
        AddHandObjectName(names, info.toolInHandName);
        AddHandObjectName(names, info.toolHarvestingName);
        AddHandObjectName(names, info.carriedResourceName);
    }

    private HashSet<string> CollectHandObjectNames()
    {
        var names = new HashSet<string>();
        var pm = ResolvePrefabManager();
        if (pm == null)
            return names;

        AddHandObjectName(names, pm.weaponInHandName);
        AddResourceHandObjectNames(names, pm.berriesInfo);
        AddResourceHandObjectNames(names, pm.woodInfo);
        AddResourceHandObjectNames(names, pm.goldInfo);
        AddResourceHandObjectNames(names, pm.farmInfo);
        return names;
    }

    private void HideAllHandObjects(UnitView view)
    {
        if (view.go == null)
            return;

        foreach (string name in CollectHandObjectNames())
        {
            Transform t = FindHandObject(view.go.transform, name);
            if (t != null)
                t.gameObject.SetActive(false);
        }
        view.currentThingInHand = null;
        UpdateCarryBool(view, null);
    }

    private static void SetAnimatorBoolByName(UnitView view, string name, bool value)
    {
        if (string.IsNullOrEmpty(name) || view.animator == null)
            return;
        int h = Animator.StringToHash(name);
        if (view.animatorBoolParameters.Contains(h))
            view.animator.SetBool(h, value);
    }

    private static void FireAnimatorTriggerByName(UnitView view, string name)
    {
        if (string.IsNullOrEmpty(name) || view.animator == null)
            return;
        int h = Animator.StringToHash(name);
        if (view.animatorTriggerParameters.Contains(h))
            view.animator.SetTrigger(h);
    }

    // 切换搬运动画 bool (carryingLight/Heavy 等), 清掉上一个
    private static void UpdateCarryBool(UnitView view, string carryName)
    {
        int target = string.IsNullOrEmpty(carryName) ? 0 : Animator.StringToHash(carryName);
        if (view.activeCarryBool == target)
            return;
        if (view.activeCarryBool != 0 && view.animator != null &&
            view.animatorBoolParameters.Contains(view.activeCarryBool))
            view.animator.SetBool(view.activeCarryBool, false);
        view.activeCarryBool = target;
        if (target != 0 && view.animator != null && view.animatorBoolParameters.Contains(target))
            view.animator.SetBool(target, true);
    }

    private void ApplyUnitAnimation(UnitView view, Rts.V1.UnitStateSnapshot u)
    {
        bool stateChanged = view.lastState != (int)u.State;

        ResourceInfo info = ResourceInfoFor(u.CarriedRaw);
        bool working = u.State == Rts.V1.UnitState.Working;
        bool attacking = u.State == Rts.V1.UnitState.Attacking;
        bool finishingGather = working && u.CarriedAmount >= NetworkVillagerCarryCapacity;
        bool carrying = u.CarriedAmount > 0 && !working && !attacking;
        bool showCarriedResource = carrying || finishingGather;
        bool moving = u.State == Rts.V1.UnitState.Moving;
        bool carryingMove = moving && carrying;

        SetAnimatorBool(view, IsMovingParameter, moving);
        SetAnimatorBool(view, WalkingParameter, carryingMove);
        SetAnimatorBool(view, SprintingParameter, false);
        SetAnimatorBool(view, InstantParameter, false);
        SetAnimatorBool(view, WorkingParameter, working && !finishingGather);
        SetAnimatorBool(view, IsFightingParameter, attacking);
        SetAnimatorBool(view, IsDeadParameter, u.State == Rts.V1.UnitState.Dead);

        if (working && !finishingGather)
        {
            // 进入采集瞬间触发对应动作 (砍/挖/采/收), 并把工具拿到手里
            if (stateChanged)
            {
                if (info != null && !string.IsNullOrEmpty(info.harvestAnimation))
                    FireAnimatorTriggerByName(view, info.harvestAnimation);
                else
                    FireAnimatorTrigger(view, WorkTriggerForRaw(u.CarriedRaw));
            }
            SetThingInHand(view, info != null ? info.toolHarvestingName : null);
        }
        else if (attacking)
        {
            var pm = ResolvePrefabManager();
            SetThingInHand(view, pm != null ? pm.weaponInHandName : null);
        }
        else if (showCarriedResource)
        {
            // 背着资源走 -> 手里换成资源(篮子/原木等) + 搬运动画
            SetThingInHand(view, info != null ? info.carriedResourceName : null);
        }
        else
        {
            SetThingInHand(view, null);
        }

        // 进入攻击瞬间触发一次挥击
        if (u.State == Rts.V1.UnitState.Attacking &&
            view.lastState != (int)Rts.V1.UnitState.Attacking)
            FireAnimatorTrigger(view, AttackTrigger);

        UpdateCarryBool(view, showCarriedResource && info != null ? info.carryAnimation : null);

        view.lastState = (int)u.State;
        view.lastCarriedAmount = (int)u.CarriedAmount;
        view.lastCarriedRaw = u.CarriedRaw;
    }

    private void BindAuthoredBase(ulong id, Rts.V1.BuildingStateSnapshot snapshot)
    {
        if (buildingViews.TryGetValue(id, out GameObject existing) && existing != null)
            return;

        Vector3 serverPosition = ToWorld(snapshot.Position);
        Building closest = null;
        float closestDistance = 36f;
        foreach (Building building in Object.FindObjectsOfType<Building>())
        {
            if (building == null || building.buildingStats == null ||
                (int)building.buildingStats.buildingTeam != (int)snapshot.Team)
                continue;

            Vector3 delta = building.transform.position - serverPosition;
            float horizontalDistance = delta.x * delta.x + delta.z * delta.z;
            if (horizontalDistance < closestDistance)
            {
                closestDistance = horizontalDistance;
                closest = building;
            }
        }

        if (closest == null)
        {
            Debug.LogWarning("[NetRender] no authored base found for team " + snapshot.Team);
            return;
        }

        GameObject go = closest.gameObject;
        EnsureCollider(go); // 保证基地能被右键射线命中 (才能下达拆基地的攻击指令)
        NetEntityView view = go.GetComponent<NetEntityView>();
        if (view == null)
            view = go.AddComponent<NetEntityView>();
        view.Id = id;
        view.EntityType = Rts.V1.EntityType.EntityBuilding;
        view.Team = (int)snapshot.Team;
        view.BuildingType = snapshot.BuildingType;

        VillagerInn inn = go.GetComponent<VillagerInn>();
        if (inn != null)
            inn.enabled = false;
        Barracks barracks = go.GetComponent<Barracks>();
        if (barracks != null)
            barracks.enabled = false;

        buildingViews[id] = go;
        buildingIsConstruction[id] = false;
    }

    private static void DisableOfflineBattleControls()
    {
        if (SelectionManager.instance != null)
            SelectionManager.instance.enabled = false;
        if (InteractionManager.instance != null)
            InteractionManager.instance.enabled = false;
        if (ConstructionManager.instance != null)
            ConstructionManager.instance.enabled = false;
        if (MovementManager.instance != null)
            MovementManager.instance.enabled = false;
    }

    // server yaw = atan2(dx, dz) 弧度, 绕 Y 轴; 0 朝 +Z
    private static Quaternion YawToRot(float yawRadians)
    {
        return Quaternion.Euler(0f, yawRadians * Mathf.Rad2Deg, 0f);
    }

    // 服务器坐标 (x,y,z) -> Unity 世界坐标, 尽量贴地形
    private static Vector3 ToWorld(Rts.V1.Vec3 v)
    {
        if (v == null)
            return Vector3.zero;
        float y = v.Y;
        if (GameManager.instance != null && GameManager.instance.mainTerrain != null)
        {
            Terrain terrain = GameManager.instance.mainTerrain;
            Vector3 flat = new Vector3(v.X, 0f, v.Z);
            y = terrain.SampleHeight(flat) + terrain.GetPosition().y;
        }
        return new Vector3(v.X, y, v.Z);
    }
}
