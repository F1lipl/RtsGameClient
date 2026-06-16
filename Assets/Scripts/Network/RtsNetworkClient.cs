using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Threading;
using Google.Protobuf;
using Rts.V1;
using UnityEngine;

public class RtsNetworkClient : MonoBehaviour
{
    public static RtsNetworkClient Instance { get; private set; }

    public event Action Connected;
    public event Action Disconnected;
    public event Action<string> LogReceived;
    public event Action<LoginRsp> LoginRspReceived;
    public event Action<CreateRoomRsp> CreateRoomRspReceived;
    public event Action<JoinRoomRsp> JoinRoomRspReceived;
    public event Action<RoomStateNtf> RoomStateReceived;
    public event Action<GameStartNtf> GameStartReceived;
    public event Action<EnterBattleRsp> EnterBattleRspReceived;
    public event Action<CommandFrameNtf> CommandFrameReceived;
    public event Action<CommandRejectedNtf> CommandRejectedReceived;

    // ---- 战斗世界状态同步 (服务器权威) ----
    public event Action<SnapshotNtf> SnapshotReceived;
    public event Action<WorldDeltaNtf> WorldDeltaReceived;
    public event Action<EntitySpawnNtf> EntitySpawnReceived;
    public event Action<EntityDespawnNtf> EntityDespawnReceived;
    public event Action<GameOverNtf> GameOverReceived;
    public event Action<PongRsp> PongReceived;

    private static readonly byte[] EmptyBody = new byte[0];

    private readonly object connectionLock = new object();
    private readonly object sendLock = new object();
    private readonly ConcurrentQueue<Action> mainThreadActions = new ConcurrentQueue<Action>();
    private readonly ConcurrentQueue<string> logMessages = new ConcurrentQueue<string>();
    private readonly ConcurrentQueue<RtsPacket> incomingPackets = new ConcurrentQueue<RtsPacket>();

    private TcpClient tcpClient;
    private NetworkStream networkStream;
    private Thread connectThread;
    private Thread receiveThread;
    private volatile bool isRunning;

    // 心跳: 空闲超过该秒数就发一个 PingReq, 避免被网关 30s 收包超时断开
    private const float HeartbeatIntervalSeconds = 10f;
    private float heartbeatTimer;

    public bool IsConnected
    {
        get
        {
            lock (connectionLock)
            {
                return tcpClient != null && tcpClient.Connected && networkStream != null;
            }
        }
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
        Action action;
        while (mainThreadActions.TryDequeue(out action))
        {
            action();
        }

        string message;
        while (logMessages.TryDequeue(out message))
        {
            Debug.Log("[RTS] " + message);
            if (LogReceived != null)
                LogReceived(message);
        }

        RtsPacket packet;
        while (incomingPackets.TryDequeue(out packet))
        {
            DispatchPacket(packet);
        }

        // 心跳: 连着且空闲满 HeartbeatIntervalSeconds 就发一个 PingReq
        if (IsConnected)
        {
            heartbeatTimer += Time.unscaledDeltaTime;
            if (heartbeatTimer >= HeartbeatIntervalSeconds)
                SendHeartbeat();
        }
        else
        {
            heartbeatTimer = 0f;
        }
    }

    private void SendHeartbeat()
    {
        PingReq ping = new PingReq
        {
            ClientTimeMs = (ulong)System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
        Send(RtsMessageId.PingReq, ping); // 成功发送会把 heartbeatTimer 归零
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;

        Disconnect(false);
    }

    public void Connect(string host, int port)
    {
        if (string.IsNullOrEmpty(host) || host.Trim().Length == 0)
        {
            QueueLog("Host is empty.");
            return;
        }

        host = host.Trim();

        if (port <= 0 || port > 65535)
        {
            QueueLog("Port is invalid: " + port);
            return;
        }

        if (IsConnected)
        {
            QueueLog("Already connected.");
            return;
        }

        Disconnect(false);
        isRunning = true;

        connectThread = new Thread(() => ConnectLoop(host, port));
        connectThread.IsBackground = true;
        connectThread.Start();

        QueueLog("Connecting to " + host + ":" + port + "...");
    }

    public void Disconnect()
    {
        Disconnect(true);
    }

    public bool Send(RtsMessageId messageId, IMessage message)
    {
        byte[] body = message == null ? EmptyBody : message.ToByteArray();
        return Send(messageId, body);
    }

    public bool Send(RtsMessageId messageId, byte[] body)
    {
        if (body == null)
            body = EmptyBody;

        NetworkStream stream;
        lock (connectionLock)
        {
            stream = networkStream;
        }

        if (stream == null)
        {
            QueueLog("Send failed, not connected: " + messageId);
            return false;
        }

        try
        {
            byte[] packet = RtsPacketCodec.Encode(messageId, body);
            lock (sendLock)
            {
                stream.Write(packet, 0, packet.Length);
                stream.Flush();
            }

            heartbeatTimer = 0f; // 有主动发包就重置空闲计时
            QueueLog("Sent " + messageId + ", body=" + body.Length + " bytes.");
            return true;
        }
        catch (Exception ex)
        {
            QueueLog("Send failed: " + ex.Message);
            Disconnect(true);
            return false;
        }
    }

    private void ConnectLoop(string host, int port)
    {
        try
        {
            TcpClient client = new TcpClient();
            client.NoDelay = true;
            client.Connect(host, port);

            if (!isRunning)
            {
                client.Close();
                return;
            }

            lock (connectionLock)
            {
                tcpClient = client;
                networkStream = client.GetStream();
            }

            QueueLog("Connected.");
            QueueMainThreadAction(() =>
            {
                if (Connected != null)
                    Connected();
            });

            receiveThread = new Thread(ReceiveLoop);
            receiveThread.IsBackground = true;
            receiveThread.Start();
        }
        catch (Exception ex)
        {
            isRunning = false;
            CloseSocket();
            QueueLog("Connect failed: " + ex.Message);
            QueueMainThreadAction(() =>
            {
                if (Disconnected != null)
                    Disconnected();
            });
        }
    }

    private void ReceiveLoop()
    {
        byte[] readBuffer = new byte[8192];
        List<byte> pendingBytes = new List<byte>(8192);

        try
        {
            while (isRunning)
            {
                NetworkStream stream;
                lock (connectionLock)
                {
                    stream = networkStream;
                }

                if (stream == null)
                    break;

                int read = stream.Read(readBuffer, 0, readBuffer.Length);
                if (read <= 0)
                    break;

                for (int i = 0; i < read; ++i)
                    pendingBytes.Add(readBuffer[i]);

                DecodePendingPackets(pendingBytes);
            }
        }
        catch (Exception ex)
        {
            if (isRunning)
                QueueLog("Receive failed: " + ex.Message);
        }

        if (isRunning)
        {
            isRunning = false;
            CloseSocket();
            QueueLog("Disconnected by remote.");
            QueueMainThreadAction(() =>
            {
                if (Disconnected != null)
                    Disconnected();
            });
        }
    }

    private void DecodePendingPackets(List<byte> pendingBytes)
    {
        while (pendingBytes.Count >= RtsPacketCodec.HeaderLength)
        {
            byte[] buffer = pendingBytes.ToArray();

            RtsPacketHeader header;
            if (!RtsPacketCodec.TryDecodeHeader(buffer, 0, buffer.Length, out header))
            {
                pendingBytes.Clear();
                throw new InvalidOperationException("Invalid RTS packet header.");
            }

            if (pendingBytes.Count < header.PacketLength)
                return;

            RtsPacket packet;
            int consumed;
            if (!RtsPacketCodec.TryDecodePacket(buffer, 0, buffer.Length, out packet, out consumed))
            {
                pendingBytes.Clear();
                throw new InvalidOperationException("Invalid RTS packet body.");
            }

            incomingPackets.Enqueue(packet);
            pendingBytes.RemoveRange(0, consumed);
        }
    }

    private void DispatchPacket(RtsPacket packet)
    {
        try
        {
            switch (packet.MessageId)
            {
                case RtsMessageId.LoginRsp:
                    Raise(LoginRspReceived, LoginRsp.Parser.ParseFrom(packet.Body));
                    break;
                case RtsMessageId.CreateRoomRsp:
                    Raise(CreateRoomRspReceived, CreateRoomRsp.Parser.ParseFrom(packet.Body));
                    break;
                case RtsMessageId.JoinRoomRsp:
                    Raise(JoinRoomRspReceived, JoinRoomRsp.Parser.ParseFrom(packet.Body));
                    break;
                case RtsMessageId.RoomStateNtf:
                    Raise(RoomStateReceived, RoomStateNtf.Parser.ParseFrom(packet.Body));
                    break;
                case RtsMessageId.GameStartNtf:
                    Raise(GameStartReceived, GameStartNtf.Parser.ParseFrom(packet.Body));
                    break;
                case RtsMessageId.EnterBattleRsp:
                    Raise(EnterBattleRspReceived, EnterBattleRsp.Parser.ParseFrom(packet.Body));
                    break;
                case RtsMessageId.CommandFrameNtf:
                    Raise(CommandFrameReceived, CommandFrameNtf.Parser.ParseFrom(packet.Body));
                    break;
                case RtsMessageId.CommandRejectedNtf:
                    Raise(CommandRejectedReceived, CommandRejectedNtf.Parser.ParseFrom(packet.Body));
                    break;
                case RtsMessageId.SnapshotNtf:
                    Raise(SnapshotReceived, SnapshotNtf.Parser.ParseFrom(packet.Body));
                    break;
                case RtsMessageId.WorldDeltaNtf:
                    Raise(WorldDeltaReceived, WorldDeltaNtf.Parser.ParseFrom(packet.Body));
                    break;
                case RtsMessageId.EntitySpawnNtf:
                    Raise(EntitySpawnReceived, EntitySpawnNtf.Parser.ParseFrom(packet.Body));
                    break;
                case RtsMessageId.EntityDespawnNtf:
                    Raise(EntityDespawnReceived, EntityDespawnNtf.Parser.ParseFrom(packet.Body));
                    break;
                case RtsMessageId.GameOverNtf:
                    Raise(GameOverReceived, GameOverNtf.Parser.ParseFrom(packet.Body));
                    break;
                case RtsMessageId.PongRsp:
                    Raise(PongReceived, PongRsp.Parser.ParseFrom(packet.Body));
                    break;
                default:
                    QueueLog("Unhandled message: " + packet.MessageId + ", body=" + packet.Body.Length + " bytes.");
                    break;
            }
        }
        catch (Exception ex)
        {
            QueueLog("Dispatch failed for " + packet.MessageId + ": " + ex.Message);
        }
    }

    private void Disconnect(bool notify)
    {
        bool wasRunning = isRunning || tcpClient != null || networkStream != null;
        isRunning = false;
        CloseSocket();

        if (notify && wasRunning)
        {
            QueueLog("Disconnected.");
            QueueMainThreadAction(() =>
            {
                if (Disconnected != null)
                    Disconnected();
            });
        }
    }

    private void CloseSocket()
    {
        lock (connectionLock)
        {
            if (networkStream != null)
            {
                try { networkStream.Close(); }
                catch { }
                networkStream = null;
            }

            if (tcpClient != null)
            {
                try { tcpClient.Close(); }
                catch { }
                tcpClient = null;
            }
        }
    }

    private void QueueMainThreadAction(Action action)
    {
        if (action != null)
            mainThreadActions.Enqueue(action);
    }

    private void QueueLog(string message)
    {
        logMessages.Enqueue(message);
    }

    private static void Raise<T>(Action<T> handler, T message)
    {
        if (handler != null)
            handler(message);
    }
}
