using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 联机战斗状态接收 / 应用层 (服务器权威 state-sync 的客户端侧)。
///
/// 职责: 接收服务器下发的世界状态 (单位/建筑/资源场/掉落物/玩家资源),
/// 维护一份权威实体表, 并以高层事件抛给渲染层 (NetworkBattleRenderer)。
/// 本组件只管"数据", 不碰场景物体。
///
/// 联机/单机分流: 由 BattleNetMode.IsOnline 控制 (见文件末尾)。
/// </summary>
public class NetworkBattleSync : MonoBehaviour
{
    public static NetworkBattleSync Instance { get; private set; }

    [Tooltip("把收到的快照/增量/生灭打到 Console, 便于联调验证。")]
    public bool verboseLogging = false;

    // ---- 权威世界状态: entity id -> 最新状态 ----
    private readonly Dictionary<ulong, Rts.V1.UnitStateSnapshot> units =
        new Dictionary<ulong, Rts.V1.UnitStateSnapshot>();
    private readonly Dictionary<ulong, Rts.V1.BuildingStateSnapshot> buildings =
        new Dictionary<ulong, Rts.V1.BuildingStateSnapshot>();
    private readonly Dictionary<ulong, Rts.V1.ResourceFieldStateSnapshot> fields =
        new Dictionary<ulong, Rts.V1.ResourceFieldStateSnapshot>();
    private readonly Dictionary<ulong, Rts.V1.ResourceDropStateSnapshot> drops =
        new Dictionary<ulong, Rts.V1.ResourceDropStateSnapshot>();
    private readonly Dictionary<ulong, Rts.V1.PlayerResources> resources =
        new Dictionary<ulong, Rts.V1.PlayerResources>();

    private ulong lastAppliedTick;
    private RtsNetworkClient client;
    private bool subscribed;

    // ---- 本地玩家身份 (用于区分"我方/敌方") ----
    public ulong LocalUid { get; private set; }
    public int LocalTeam { get; private set; } = -1; // -1 = 未知

    // ---- 高层事件 (渲染层订阅) ----
    public event Action<ulong, Rts.V1.UnitStateSnapshot> UnitSpawnedOrUpdated;
    public event Action<ulong> UnitDespawned;
    public event Action<ulong, Rts.V1.BuildingStateSnapshot> BuildingSpawnedOrUpdated;
    public event Action<ulong> BuildingDespawned;
    public event Action<ulong, Rts.V1.ResourceFieldStateSnapshot> FieldSpawnedOrUpdated;
    public event Action<ulong> FieldDespawned;
    public event Action<ulong, Rts.V1.ResourceDropStateSnapshot> DropSpawnedOrUpdated;
    public event Action<ulong> DropDespawned;
    public event Action<ulong, Rts.V1.PlayerResources> ResourcesUpdated;
    public event Action<Rts.V1.Team> BattleEnded;

    public IReadOnlyDictionary<ulong, Rts.V1.UnitStateSnapshot> Units { get { return units; } }
    public IReadOnlyDictionary<ulong, Rts.V1.PlayerResources> Resources { get { return resources; } }
    public ulong LastAppliedTick { get { return lastAppliedTick; } }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance != null)
            return;
        GameObject go = new GameObject("NetworkBattleSync");
        go.AddComponent<NetworkBattleSync>();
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

    private void OnEnable() { TrySubscribe(); }
    private void OnDisable() { Unsubscribe(); }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
        Unsubscribe();
    }

    private void Update()
    {
        if (!subscribed)
            TrySubscribe();
    }

    private void TrySubscribe()
    {
        if (subscribed)
            return;
        client = RtsNetworkClient.Instance;
        if (client == null)
            return;

        client.SnapshotReceived += OnSnapshot;
        client.WorldDeltaReceived += OnWorldDelta;
        client.EntitySpawnReceived += OnEntitySpawn;
        client.EntityDespawnReceived += OnEntityDespawn;
        client.GameOverReceived += OnGameOver;

        client.LoginRspReceived += OnLoginRsp;
        client.JoinRoomRspReceived += OnJoinRoomRsp;
        client.CreateRoomRspReceived += OnCreateRoomRsp;
        client.RoomStateReceived += OnRoomState;
        client.GameStartReceived += OnGameStart;
        client.EnterBattleRspReceived += OnEnterBattleRsp;
        subscribed = true;
    }

    private void Unsubscribe()
    {
        if (!subscribed || client == null)
            return;

        client.SnapshotReceived -= OnSnapshot;
        client.WorldDeltaReceived -= OnWorldDelta;
        client.EntitySpawnReceived -= OnEntitySpawn;
        client.EntityDespawnReceived -= OnEntityDespawn;
        client.GameOverReceived -= OnGameOver;

        client.LoginRspReceived -= OnLoginRsp;
        client.JoinRoomRspReceived -= OnJoinRoomRsp;
        client.CreateRoomRspReceived -= OnCreateRoomRsp;
        client.RoomStateReceived -= OnRoomState;
        client.GameStartReceived -= OnGameStart;
        client.EnterBattleRspReceived -= OnEnterBattleRsp;
        subscribed = false;
    }

    // ---- 本地身份 ----

    private void OnLoginRsp(Rts.V1.LoginRsp rsp)
    {
        if (rsp.Code == Rts.V1.ErrorCode.ErrorNone)
        {
            LocalUid = rsp.Uid;
            BattleNetMode.LocalUid = rsp.Uid;
        }
    }

    private void OnJoinRoomRsp(Rts.V1.JoinRoomRsp rsp)
    {
        if (rsp.Code == Rts.V1.ErrorCode.ErrorNone)
        {
            SetLocalTeam((int)rsp.AssignedTeam);
            if (rsp.RoomId != 0) BattleNetMode.RoomId = rsp.RoomId;
        }
    }

    private void OnCreateRoomRsp(Rts.V1.CreateRoomRsp rsp)
    {
        if (rsp.Code == Rts.V1.ErrorCode.ErrorNone && rsp.RoomId != 0)
            BattleNetMode.RoomId = rsp.RoomId;
    }

    private void OnGameStart(Rts.V1.GameStartNtf ntf)
    {
        BattleNetMode.IsOnline = true; // 收到服务器开局 => 进入联机, 关掉本地单机仿真
        if (ntf.RoomId != 0) BattleNetMode.RoomId = ntf.RoomId;
    }

    private void OnEnterBattleRsp(Rts.V1.EnterBattleRsp rsp)
    {
        BattleNetMode.IsOnline = true; // 同上, 兜底另一条进战斗路径
        if (rsp.RoomId != 0) BattleNetMode.RoomId = rsp.RoomId;
    }

    private void OnRoomState(Rts.V1.RoomStateNtf ntf)
    {
        foreach (var p in ntf.Players)
        {
            if (p.Uid == LocalUid)
            {
                SetLocalTeam((int)p.Team);
                break;
            }
        }
    }

    private void SetLocalTeam(int team)
    {
        LocalTeam = team;
        BattleNetMode.LocalTeam = team;
    }

    // ---- 世界状态接收 (主线程) ----

    private void OnSnapshot(Rts.V1.SnapshotNtf ntf)
    {
        lastAppliedTick = ntf.ServerTick;

        // 单位
        var goneUnits = new HashSet<ulong>(units.Keys);
        units.Clear();
        foreach (var u in ntf.Units)
        {
            units[u.Id] = u;
            RaiseUnit(u);
            goneUnits.Remove(u.Id);
        }
        foreach (var id in goneUnits) RaiseUnitDespawn(id);

        // 建筑
        var goneBuildings = new HashSet<ulong>(buildings.Keys);
        buildings.Clear();
        foreach (var b in ntf.Buildings)
        {
            buildings[b.Id] = b;
            RaiseBuilding(b);
            goneBuildings.Remove(b.Id);
        }
        foreach (var id in goneBuildings) RaiseBuildingDespawn(id);

        // 资源场
        var goneFields = new HashSet<ulong>(fields.Keys);
        fields.Clear();
        foreach (var f in ntf.ResourceFields)
        {
            fields[f.Id] = f;
            RaiseField(f);
            goneFields.Remove(f.Id);
        }
        foreach (var id in goneFields) RaiseFieldDespawn(id);

        // 掉落物
        var goneDrops = new HashSet<ulong>(drops.Keys);
        drops.Clear();
        foreach (var d in ntf.ResourceDrops)
        {
            drops[d.Id] = d;
            RaiseDrop(d);
            goneDrops.Remove(d.Id);
        }
        foreach (var id in goneDrops) RaiseDropDespawn(id);

        // 玩家资源
        foreach (var r in ntf.Resources)
        {
            resources[r.Uid] = r;
            RaiseResources(r);
        }

        if (verboseLogging)
            Debug.Log("[NetSync] SNAPSHOT tick=" + ntf.ServerTick +
                      " units=" + ntf.Units.Count + " buildings=" + ntf.Buildings.Count +
                      " fields=" + ntf.ResourceFields.Count);
    }

    private void OnWorldDelta(Rts.V1.WorldDeltaNtf ntf)
    {
        if (ntf.ServerTick < lastAppliedTick)
            return;
        lastAppliedTick = ntf.ServerTick;

        foreach (var u in ntf.Units)
        {
            units[u.Id] = u;
            RaiseUnit(u);
        }
        foreach (var b in ntf.Buildings)
        {
            buildings[b.Id] = b;
            RaiseBuilding(b);
        }
        foreach (var r in ntf.Resources)
        {
            resources[r.Uid] = r;
            RaiseResources(r);
        }
    }

    private void OnEntitySpawn(Rts.V1.EntitySpawnNtf ntf)
    {
        try
        {
            switch (ntf.EntityType)
            {
                case Rts.V1.EntityType.EntityUnit:
                {
                    var u = Rts.V1.UnitStateSnapshot.Parser.ParseFrom(ntf.EntityState);
                    units[u.Id] = u;
                    RaiseUnit(u);
                    break;
                }
                case Rts.V1.EntityType.EntityBuilding:
                {
                    var b = Rts.V1.BuildingStateSnapshot.Parser.ParseFrom(ntf.EntityState);
                    buildings[b.Id] = b;
                    RaiseBuilding(b);
                    break;
                }
                case Rts.V1.EntityType.EntityResourceField:
                {
                    var f = Rts.V1.ResourceFieldStateSnapshot.Parser.ParseFrom(ntf.EntityState);
                    fields[f.Id] = f;
                    RaiseField(f);
                    break;
                }
                case Rts.V1.EntityType.EntityResourceDrop:
                {
                    var d = Rts.V1.ResourceDropStateSnapshot.Parser.ParseFrom(ntf.EntityState);
                    drops[d.Id] = d;
                    RaiseDrop(d);
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[NetSync] EntitySpawn parse failed: " + ex.Message);
        }
    }

    private void OnEntityDespawn(Rts.V1.EntityDespawnNtf ntf)
    {
        if (ntf.Entity == null)
            return;
        ulong id = ntf.Entity.Id;
        switch (ntf.Entity.Type)
        {
            case Rts.V1.EntityType.EntityUnit: units.Remove(id); RaiseUnitDespawn(id); break;
            case Rts.V1.EntityType.EntityBuilding: buildings.Remove(id); RaiseBuildingDespawn(id); break;
            case Rts.V1.EntityType.EntityResourceField: fields.Remove(id); RaiseFieldDespawn(id); break;
            case Rts.V1.EntityType.EntityResourceDrop: drops.Remove(id); RaiseDropDespawn(id); break;
        }
    }

    private void OnGameOver(Rts.V1.GameOverNtf ntf)
    {
        if (verboseLogging)
            Debug.Log("[NetSync] GAME OVER winner=" + ntf.Winner);
        var h = BattleEnded;
        if (h != null) h(ntf.Winner);
    }

    /// <summary>把当前已知的全部实体重新以事件抛出一遍 (渲染层切场景后重建用)。</summary>
    public void ReplayState()
    {
        foreach (var kv in units) RaiseUnit(kv.Value);
        foreach (var kv in buildings) RaiseBuilding(kv.Value);
        foreach (var kv in fields) RaiseField(kv.Value);
        foreach (var kv in drops) RaiseDrop(kv.Value);
        foreach (var kv in resources) RaiseResources(kv.Value);
    }

    /// <summary>切换/重开一局前清空。</summary>
    public void Reset()
    {
        units.Clear();
        buildings.Clear();
        fields.Clear();
        drops.Clear();
        resources.Clear();
        lastAppliedTick = 0;
    }

    // ---- 事件转发 ----
    private void RaiseUnit(Rts.V1.UnitStateSnapshot u) { var h = UnitSpawnedOrUpdated; if (h != null) h(u.Id, u); }
    private void RaiseUnitDespawn(ulong id) { var h = UnitDespawned; if (h != null) h(id); }
    private void RaiseBuilding(Rts.V1.BuildingStateSnapshot b) { var h = BuildingSpawnedOrUpdated; if (h != null) h(b.Id, b); }
    private void RaiseBuildingDespawn(ulong id) { var h = BuildingDespawned; if (h != null) h(id); }
    private void RaiseField(Rts.V1.ResourceFieldStateSnapshot f) { var h = FieldSpawnedOrUpdated; if (h != null) h(f.Id, f); }
    private void RaiseFieldDespawn(ulong id) { var h = FieldDespawned; if (h != null) h(id); }
    private void RaiseDrop(Rts.V1.ResourceDropStateSnapshot d) { var h = DropSpawnedOrUpdated; if (h != null) h(d.Id, d); }
    private void RaiseDropDespawn(ulong id) { var h = DropDespawned; if (h != null) h(id); }
    private void RaiseResources(Rts.V1.PlayerResources r) { var h = ResourcesUpdated; if (h != null) h(r.Uid, r); }
}

/// <summary>
/// 联机/单机的全局开关与本地玩家身份。
/// IsOnline==true 时, 本地权威逻辑 (AIManager / GameManager 胜负) 早退, 世界交给服务器。
/// </summary>
public static class BattleNetMode
{
    public static bool IsOnline { get; set; }
    public static ulong LocalUid { get; set; }
    public static int LocalTeam { get; set; } = -1;
    public static ulong RoomId { get; set; } // 当前所在房间; 指令需带上以便服务器分片路由

    // 进程内唯一 token: 同一台机器多开客户端时, 即使账号相同也能拿到不同 uid
    // (服务器 uid = hash(account + ":" + token))。进程内稳定, 重连不变。
    private static string _instanceToken;
    public static string InstanceToken
    {
        get
        {
            if (string.IsNullOrEmpty(_instanceToken))
                _instanceToken = System.Guid.NewGuid().ToString("N");
            return _instanceToken;
        }
    }
}
