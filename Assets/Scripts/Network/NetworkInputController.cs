using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.EventSystems;

/// <summary>
/// 联机战斗输入层: 把玩家操作转成服务器指令 (MoveCmd/AttackCmd/HarvestCmd/...).
///
/// 仅在 BattleNetMode.IsOnline 时工作。通过射线命中带 NetEntityView 的物体来识别点击对象。
/// 选中的是服务器单位 (我方), 指令携带 BattleNetMode.RoomId 以便服务器分片路由。
///
/// 操作:
///   左键单击   选中我方单位 / 我方建筑 (Shift 加选); 空地取消
///   左键拖框   框选我方单位
///   右键       情境指令: 空地=移动, 敌方=攻击, 资源场=采集, 掉落物=捡拾, 我方建筑=存放资源
///   S          停止     B/N/M 在鼠标处建造 资源站/村民驿站/兵营 (用选中的工人)
///   T          选中建筑时训练一个村民
/// </summary>
public class NetworkInputController : MonoBehaviour
{
    public static NetworkInputController Instance { get; private set; }

    public float clickThreshold = 8f;

    private readonly HashSet<ulong> selectedUnits = new HashSet<ulong>();
    private ulong selectedBuilding;
    private Rts.V1.BuildingType selectedBuildingType;
    private readonly Dictionary<ulong, GameObject> markers = new Dictionary<ulong, GameObject>();

    private Camera cam;
    private bool dragging;
    private Vector2 dragStart;

    // 控制面板「造建筑」按钮触发的放置模式: 选好类型后, 下一次左键点地即下达 BuildCmd
    private bool hasPendingBuild;
    private Rts.V1.BuildingType pendingBuildType;

    // ---- 供 UIManager 控制面板调用的只读选中状态 / 动作 ----
    public int SelectedUnitCount { get { return selectedUnits.Count; } }
    public bool HasSelectedBuilding { get { return selectedBuilding != 0; } }
    public Rts.V1.BuildingType SelectedBuildingType { get { return selectedBuildingType; } }

    public void UiTrain()
    {
        if (RtsNetworkClient.Instance != null)
            SendTrain(RtsNetworkClient.Instance);
    }

    public void UiStop()
    {
        if (RtsNetworkClient.Instance != null)
            SendStop(RtsNetworkClient.Instance);
    }

    // 进入放置模式: 需要先选中工人; 下一次点地放置该建筑
    public void UiBeginBuild(Rts.V1.BuildingType type)
    {
        if (selectedUnits.Count == 0)
            return;
        pendingBuildType = type;
        hasPendingBuild = true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance != null)
            return;
        GameObject go = new GameObject("NetworkInputController");
        go.AddComponent<NetworkInputController>();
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

    private void Update()
    {
        if (!BattleNetMode.IsOnline)
            return;

        RtsNetworkClient client = RtsNetworkClient.Instance;
        if (client == null || !client.IsConnected)
            return;

        if (cam == null)
            cam = Camera.main;
        if (cam == null)
            return;

        PruneSelection();

        bool overUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

        if (Input.GetMouseButtonDown(0) && !overUI)
        {
            dragging = true;
            dragStart = Input.mousePosition;
        }
        if (Input.GetMouseButtonUp(0) && dragging)
        {
            dragging = false;
            Vector2 end = Input.mousePosition;
            if (Vector2.Distance(dragStart, end) < clickThreshold)
            {
                if (hasPendingBuild)
                {
                    SendBuild(client, pendingBuildType); // 放置模式: 在点击处造建筑
                    hasPendingBuild = false;
                }
                else
                {
                    HandleClickSelect(Input.mousePosition, ShiftHeld());
                }
            }
            else
                HandleBoxSelect(dragStart, end, ShiftHeld());
        }

        if (Input.GetMouseButtonDown(1) && !overUI)
        {
            if (hasPendingBuild)
                hasPendingBuild = false; // 右键取消放置
            else
                HandleRightClick(client);
        }

        if (Input.GetKeyDown(KeyCode.S)) SendStop(client);
        if (Input.GetKeyDown(KeyCode.B)) SendBuild(client, Rts.V1.BuildingType.BuildingResourceCamp);
        if (Input.GetKeyDown(KeyCode.N)) SendBuild(client, Rts.V1.BuildingType.BuildingVillagerInn);
        if (Input.GetKeyDown(KeyCode.M)) SendBuild(client, Rts.V1.BuildingType.BuildingBarracks);
        if (Input.GetKeyDown(KeyCode.T)) SendTrain(client);

        RefreshMarkers();
    }

    // ---- 选择 ----

    private void HandleClickSelect(Vector2 screenPos, bool additive)
    {
        if (Physics.Raycast(cam.ScreenPointToRay(screenPos), out RaycastHit hit, 5000f))
        {
            NetEntityView ev = hit.collider.GetComponentInParent<NetEntityView>();
            if (ev != null && ev.IsUnit && ev.Team == BattleNetMode.LocalTeam)
            {
                if (!additive)
                    selectedUnits.Clear();
                selectedUnits.Add(ev.Id);
                selectedBuilding = 0;
                return;
            }
            if (ev != null && ev.IsBuilding && ev.Team == BattleNetMode.LocalTeam)
            {
                selectedUnits.Clear();
                selectedBuilding = ev.Id;
                selectedBuildingType = ev.BuildingType;
                return;
            }
        }

        if (!additive)
        {
            selectedUnits.Clear();
            selectedBuilding = 0;
        }
    }

    private void HandleBoxSelect(Vector2 a, Vector2 b, bool additive)
    {
        if (!additive)
            selectedUnits.Clear();
        selectedBuilding = 0;

        Rect rect = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y),
                                    Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));

        foreach (NetEntityView view in NetEntityView.All)
        {
            if (view == null || !view.IsUnit || view.Team != BattleNetMode.LocalTeam)
                continue;
            Vector3 sp = cam.WorldToScreenPoint(view.transform.position);
            if (sp.z > 0f && rect.Contains(new Vector2(sp.x, sp.y)))
                selectedUnits.Add(view.Id);
        }
    }

    // ---- 右键情境指令 ----

    private void HandleRightClick(RtsNetworkClient client)
    {
        if (selectedUnits.Count == 0)
            return;
        if (!Physics.Raycast(cam.ScreenPointToRay(Input.mousePosition), out RaycastHit hit, 5000f))
            return;

        NetEntityView ev = hit.collider.GetComponentInParent<NetEntityView>();
        if (ev != null)
        {
            switch (ev.EntityType)
            {
                case Rts.V1.EntityType.EntityResourceField:
                    SendHarvest(client, ev.Id);
                    return;
                case Rts.V1.EntityType.EntityResourceDrop:
                    SendPickup(client, ev.Id);
                    return;
                case Rts.V1.EntityType.EntityUnit:
                    if (ev.Team != BattleNetMode.LocalTeam)
                    {
                        SendAttack(client, ev.Id, Rts.V1.EntityType.EntityUnit);
                        return;
                    }
                    break;
                case Rts.V1.EntityType.EntityBuilding:
                    if (ev.Team != BattleNetMode.LocalTeam)
                    {
                        SendAttack(client, ev.Id, Rts.V1.EntityType.EntityBuilding);
                        return;
                    }
                    SendStore(client, ev.Id); // 我方建筑 -> 存放资源
                    return;
            }
        }

        SendMove(client, hit.point);
    }

    // ---- 指令发送 ----

    private void AddSelected(Google.Protobuf.Collections.RepeatedField<ulong> list)
    {
        foreach (ulong id in selectedUnits)
            list.Add(id);
    }

    private void SendMove(RtsNetworkClient client, Vector3 point)
    {
        var cmd = new Rts.V1.MoveCmd
        {
            RoomId = BattleNetMode.RoomId,
            TargetPosition = new Rts.V1.Vec3 { X = point.x, Y = 0f, Z = point.z },
            AttackMove = false
        };
        AddSelected(cmd.ActorUnitIds);
        AddNavPath(cmd, point); // 方案A: 附带 NavMesh 折线路径
        client.Send(RtsMessageId.MoveCmd, cmd);
    }

    // 用客户端已烘焙的 NavMesh, 从选中单位质心算到目标的折线, 填进 MoveCmd.path。
    // 算不出 (无 NavMesh / 离网格太远 / 不可达) 就留空, 服务器退化为直线走 target。
    private void AddNavPath(Rts.V1.MoveCmd cmd, Vector3 dest)
    {
        Vector3 start = Vector3.zero;
        int n = 0;
        foreach (ulong id in selectedUnits)
        {
            NetEntityView v = FindUnitView(id);
            if (v != null) { start += v.transform.position; n++; }
        }
        if (n == 0)
            return;
        start /= n;

        NavMeshHit sh, eh;
        if (!NavMesh.SamplePosition(start, out sh, 5f, NavMesh.AllAreas))
            return;
        if (!NavMesh.SamplePosition(dest, out eh, 5f, NavMesh.AllAreas))
            return;

        NavMeshPath navPath = new NavMeshPath();
        if (!NavMesh.CalculatePath(sh.position, eh.position, NavMesh.AllAreas, navPath))
            return;
        if (navPath.status != NavMeshPathStatus.PathComplete)
            return;

        Vector3[] corners = navPath.corners;
        if (corners.Length < 2)
            return;

        // 跳过第 0 个(起点≈当前位置), 发后续 waypoints
        for (int i = 1; i < corners.Length; i++)
            cmd.Path.Add(new Rts.V1.Vec3 { X = corners[i].x, Y = 0f, Z = corners[i].z });
    }

    private void SendAttack(RtsNetworkClient client, ulong targetId, Rts.V1.EntityType type)
    {
        var cmd = new Rts.V1.AttackCmd
        {
            RoomId = BattleNetMode.RoomId,
            Target = new Rts.V1.EntityRef { Type = type, Id = targetId }
        };
        AddSelected(cmd.ActorUnitIds);
        client.Send(RtsMessageId.AttackCmd, cmd);
    }

    private void SendHarvest(RtsNetworkClient client, ulong fieldId)
    {
        var cmd = new Rts.V1.HarvestCmd { RoomId = BattleNetMode.RoomId, ResourceFieldId = fieldId };
        AddSelected(cmd.ActorUnitIds);
        client.Send(RtsMessageId.HarvestCmd, cmd);
    }

    private void SendPickup(RtsNetworkClient client, ulong dropId)
    {
        var cmd = new Rts.V1.PickupResourceCmd { RoomId = BattleNetMode.RoomId, ResourceDropId = dropId };
        AddSelected(cmd.ActorUnitIds);
        client.Send(RtsMessageId.PickupResourceCmd, cmd);
    }

    private void SendStore(RtsNetworkClient client, ulong campId)
    {
        var cmd = new Rts.V1.StoreResourceCmd { RoomId = BattleNetMode.RoomId, ResourceCampId = campId };
        AddSelected(cmd.ActorUnitIds);
        client.Send(RtsMessageId.StoreResourceCmd, cmd);
    }

    private void SendStop(RtsNetworkClient client)
    {
        if (selectedUnits.Count == 0)
            return;
        var cmd = new Rts.V1.StopCmd { RoomId = BattleNetMode.RoomId };
        AddSelected(cmd.ActorUnitIds);
        client.Send(RtsMessageId.StopCmd, cmd);
    }

    private void SendBuild(RtsNetworkClient client, Rts.V1.BuildingType type)
    {
        if (selectedUnits.Count == 0)
            return;
        if (!Physics.Raycast(cam.ScreenPointToRay(Input.mousePosition), out RaycastHit hit, 5000f))
            return;

        var cmd = new Rts.V1.BuildCmd
        {
            RoomId = BattleNetMode.RoomId,
            BuildingType = type,
            Position = new Rts.V1.Vec3 { X = hit.point.x, Y = 0f, Z = hit.point.z },
            Yaw = 0f
        };
        foreach (ulong id in selectedUnits)
            cmd.BuilderUnitIds.Add(id);
        client.Send(RtsMessageId.BuildCmd, cmd);
    }

    private void SendTrain(RtsNetworkClient client)
    {
        if (selectedBuilding == 0)
            return;
        var cmd = new Rts.V1.TrainUnitCmd
        {
            RoomId = BattleNetMode.RoomId,
            ProducerBuildingId = selectedBuilding,
            UnitType = Rts.V1.UnitType.UnitVillager
        };
        client.Send(RtsMessageId.TrainUnitCmd, cmd);
    }

    // ---- 选择维护 / 视觉反馈 ----

    private void PruneSelection()
    {
        if (selectedUnits.Count == 0)
            return;
        List<ulong> gone = null;
        foreach (ulong id in selectedUnits)
        {
            if (FindUnitView(id) == null)
            {
                if (gone == null) gone = new List<ulong>();
                gone.Add(id);
            }
        }
        if (gone != null)
            foreach (ulong id in gone)
                selectedUnits.Remove(id);
    }

    private void RefreshMarkers()
    {
        // 删掉不再选中的标记
        List<ulong> remove = null;
        foreach (var kv in markers)
        {
            if (!selectedUnits.Contains(kv.Key))
            {
                if (kv.Value != null)
                    Destroy(kv.Value);
                if (remove == null) remove = new List<ulong>();
                remove.Add(kv.Key);
            }
        }
        if (remove != null)
            foreach (ulong id in remove)
                markers.Remove(id);

        // 给新选中的加标记
        foreach (ulong id in selectedUnits)
        {
            if (markers.ContainsKey(id))
                continue;
            NetEntityView view = FindUnitView(id);
            if (view == null)
                continue;
            GameObject m = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Collider col = m.GetComponent<Collider>();
            if (col != null)
                Destroy(col);
            m.transform.localScale = new Vector3(1.4f, 0.03f, 1.4f);
            m.transform.SetParent(view.transform, false);
            m.transform.localPosition = Vector3.zero;
            Renderer r = m.GetComponent<Renderer>();
            if (r != null)
                r.material.color = new Color(0.3f, 1f, 0.3f, 1f);
            markers[id] = m;
        }
    }

    private NetEntityView FindUnitView(ulong id)
    {
        foreach (NetEntityView v in NetEntityView.All)
        {
            if (v != null && v.IsUnit && v.Id == id)
                return v;
        }
        return null;
    }

    private static bool ShiftHeld()
    {
        return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
    }

    private void OnGUI()
    {
        if (!BattleNetMode.IsOnline || !dragging)
            return;
        Vector2 cur = Input.mousePosition;
        float xMin = Mathf.Min(dragStart.x, cur.x);
        float xMax = Mathf.Max(dragStart.x, cur.x);
        float yMin = Mathf.Min(dragStart.y, cur.y);
        float yMax = Mathf.Max(dragStart.y, cur.y);
        // 屏幕坐标(下原点) -> GUI 坐标(上原点)
        Rect r = new Rect(xMin, Screen.height - yMax, xMax - xMin, yMax - yMin);
        Color prev = GUI.color;
        GUI.color = new Color(0.4f, 1f, 0.4f, 0.25f);
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = prev;
    }
}
