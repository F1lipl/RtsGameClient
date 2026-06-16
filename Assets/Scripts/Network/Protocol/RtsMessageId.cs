public enum RtsMessageId : ushort
{
    LoginReq = 10001,
    LoginRsp = 10002,
    PingReq = 10003,
    PongRsp = 10004,

    CreateRoomReq = 10101,
    CreateRoomRsp = 10102,
    JoinRoomReq = 10103,
    JoinRoomRsp = 10104,
    LeaveRoomReq = 10105,
    RoomStateNtf = 10106,
    PlayerReadyReq = 10107,
    GameStartNtf = 10108,

    EnterBattleReq = 11001,
    MoveCmd = 11002,
    AttackCmd = 11003,
    SkillCmd = 11004,
    HarvestCmd = 11005,
    StoreResourceCmd = 11006,
    PickupResourceCmd = 11007,
    BuildCmd = 11008,
    ConstructCmd = 11009,
    TrainUnitCmd = 11010,
    StopCmd = 11011,

    EnterBattleRsp = 12001,
    CommandFrameNtf = 12002,
    CommandRejectedNtf = 12003,
    EntitySpawnNtf = 12004,
    EntityDespawnNtf = 12005,
    WorldDeltaNtf = 12006,
    SnapshotNtf = 12007,
    ResourceDeltaNtf = 12008,
    GameOverNtf = 12009,

    GateToGameEnvelope = 20001,
    GameToGateEnvelope = 20002,
    GateLinkHello = 20003,
    ClientDisconnectedNtf = 20004,

    ErrorNtf = 60001,
}

