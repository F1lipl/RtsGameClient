using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 贴在每个"服务器实体"的场景物体上, 记录它对应的服务器 id / 类型 / 队伍。
/// 输入层 (NetworkInputController) 通过射线命中物体后, 用本组件把点击映射回服务器实体。
/// 维护一个全局注册表, 方便框选时遍历所有视图。
/// </summary>
public class NetEntityView : MonoBehaviour
{
    public static readonly List<NetEntityView> All = new List<NetEntityView>();

    public ulong Id;
    public Rts.V1.EntityType EntityType;
    public int Team = -1; // -1 = 中立(资源场/掉落物)
    public Rts.V1.BuildingType BuildingType; // 仅建筑有意义, 用于决定显示哪种交互面板

    public bool IsUnit { get { return EntityType == Rts.V1.EntityType.EntityUnit; } }
    public bool IsBuilding { get { return EntityType == Rts.V1.EntityType.EntityBuilding; } }

    private void OnEnable()
    {
        if (!All.Contains(this))
            All.Add(this);
    }

    private void OnDisable()
    {
        All.Remove(this);
    }
}
