using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using Rts.V1;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class OnlineRoomMenuController : MonoBehaviour
{
    private enum PendingAction
    {
        None,
        LoginOnly,
        CreateRoom,
        JoinRoom
    }

    [Header("Panels")]
    public GameObject onlineRoot;
    public GameObject mainMenuPanel;
    public GameObject onlineMenuPanel;
    public GameObject createRoomPanel;
    public GameObject joinRoomPanel;
    public GameObject roomReadyPanel;
    public GameObject connectionPanel;
    public GameObject statusPanel;

    [Header("Connection")]
    public string defaultHost = "49.232.172.156";
    public int defaultPort = 8888;
    public bool autoConnectAndLogin = true;
    public TMP_InputField hostInput;
    public TMP_InputField portInput;
    public TMP_InputField accountInput;
    public TMP_InputField tokenInput;
    public InputField legacyHostInput;
    public InputField legacyPortInput;
    public InputField legacyAccountInput;
    public InputField legacyTokenInput;

    [Header("Room Inputs")]
    public TMP_InputField roomNameInput;
    public TMP_InputField maxPlayersInput;
    public TMP_InputField roomIdInput;
    public InputField legacyRoomNameInput;
    public InputField legacyMaxPlayersInput;
    public InputField legacyRoomIdInput;

    [Header("Room Output")]
    public TextMeshProUGUI roomIdText;
    public TextMeshProUGUI statusText;
    public TextMeshProUGUI playersText;
    public TextMeshProUGUI readyButtonText;
    public Text legacyRoomIdText;
    public Text legacyStatusText;
    public Text legacyPlayersText;
    public Text legacyReadyButtonText;
    public Text legacyMatchStateText;
    public Button copyRoomIdButton;
    public Button enterBattleButton;

    [Header("Room Flow")]
    public int defaultMaxPlayers = 2;
    public int requiredPlayersToStart = 2;
    public bool loadBattleSceneOnGameStart = true;
    public string battleSceneName = "Main";

    [Header("Auto Bind")]
    public bool autoBindByName = true;

    private readonly Queue<string> statusLines = new Queue<string>();
    private RtsNetworkClient networkClient;
    private PendingAction pendingAction;
    private bool waitingLogin;
    private bool localReady;
    private bool isRoomOwner;
    private bool battleSceneLoadRequested;
    private int lastRoomPlayerCount;
    private ulong uid;
    private ulong currentRoomId;

    private const string HostPrefKey = "rts_lobby_host";
    private const string PortPrefKey = "rts_lobby_port";
    private const string AccountPrefKey = "rts_lobby_account";
    private const string TokenPrefKey = "rts_lobby_token";
    private const string RoomNamePrefKey = "rts_lobby_room_name";

    private void Awake()
    {
        EnsureNetworkClient();

        if (autoBindByName)
            AutoBindMissingReferences();

        FillDefaultInputs();
    }

    private void OnEnable()
    {
        EnsureNetworkClient();

        if (networkClient == null)
            return;

        networkClient.Connected += OnConnected;
        networkClient.Disconnected += OnDisconnected;
        networkClient.LoginRspReceived += OnLoginRsp;
        networkClient.CreateRoomRspReceived += OnCreateRoomRsp;
        networkClient.JoinRoomRspReceived += OnJoinRoomRsp;
        networkClient.RoomStateReceived += OnRoomState;
        networkClient.GameStartReceived += OnGameStart;
        networkClient.EnterBattleRspReceived += OnEnterBattleRsp;
    }

    private void OnDisable()
    {
        if (networkClient == null)
            return;

        networkClient.Connected -= OnConnected;
        networkClient.Disconnected -= OnDisconnected;
        networkClient.LoginRspReceived -= OnLoginRsp;
        networkClient.CreateRoomRspReceived -= OnCreateRoomRsp;
        networkClient.JoinRoomRspReceived -= OnJoinRoomRsp;
        networkClient.RoomStateReceived -= OnRoomState;
        networkClient.GameStartReceived -= OnGameStart;
        networkClient.EnterBattleRspReceived -= OnEnterBattleRsp;
    }

    public void ShowModeSelect()
    {
        ShowModeSelect(true);
    }

    public void ShowCreateRoomMenu()
    {
        SetUtilityPanels(true);
        SetPanel(onlineRoot, true);
        SetPanel(mainMenuPanel, false);
        SetPanel(onlineMenuPanel, false);
        SetPanel(createRoomPanel, true);
        SetPanel(joinRoomPanel, false);
        SetPanel(roomReadyPanel, false);
        SetRoomIdText("Generating...");
        SetPlayersText("Requesting a room id from the server.");
        AppendStatus("Creating room.");
        CreateRoom();
    }

    public void ShowJoinRoomMenu()
    {
        SetUtilityPanels(true);
        SetPanel(onlineRoot, true);
        SetPanel(mainMenuPanel, false);
        SetPanel(onlineMenuPanel, false);
        SetPanel(createRoomPanel, false);
        SetPanel(joinRoomPanel, true);
        SetPanel(roomReadyPanel, false);
        AppendStatus("Join-room menu opened.");
    }

    public void BackToMainMenu()
    {
        SetUtilityPanels(false);
        SetPanel(mainMenuPanel, true);
        SetPanel(onlineRoot, false);
        SetPanel(onlineMenuPanel, false);
        SetPanel(createRoomPanel, false);
        SetPanel(joinRoomPanel, false);
        SetPanel(roomReadyPanel, false);
    }

    public void BackToOnlineMenu()
    {
        ShowModeSelect(true);
    }

    public void Connect()
    {
        if (networkClient != null && networkClient.IsConnected)
        {
            AppendStatus("Already connected.");
            return;
        }

        ConnectToServer();
    }

    public void Disconnect()
    {
        pendingAction = PendingAction.None;
        waitingLogin = false;
        uid = 0UL;
        localReady = false;
        isRoomOwner = false;
        battleSceneLoadRequested = false;
        lastRoomPlayerCount = 0;

        if (networkClient != null)
            networkClient.Disconnect();

        UpdateRoomUi(null);
    }

    public void Login()
    {
        pendingAction = PendingAction.LoginOnly;
        BeginPendingFlow();
    }

    public void CreateRoom()
    {
        SetUtilityPanels(true);
        currentRoomId = 0UL;
        localReady = false;
        isRoomOwner = false;
        battleSceneLoadRequested = false;
        lastRoomPlayerCount = 0;
        SetPanel(onlineRoot, true);
        SetPanel(mainMenuPanel, false);
        SetPanel(onlineMenuPanel, false);
        SetPanel(createRoomPanel, true);
        SetPanel(joinRoomPanel, false);
        SetPanel(roomReadyPanel, false);
        SetRoomIdText("Generating...");
        SetPlayersText("Waiting for room id.");
        SetReadyButtonText("Ready");
        pendingAction = PendingAction.CreateRoom;
        BeginPendingFlow();
    }

    public void JoinRoom()
    {
        localReady = false;
        isRoomOwner = false;
        battleSceneLoadRequested = false;
        lastRoomPlayerCount = 0;
        SetReadyButtonText("Ready");
        pendingAction = PendingAction.JoinRoom;
        BeginPendingFlow();
    }

    public void LeaveRoom()
    {
        ulong roomId;
        if (!TryReadRoomId(out roomId))
            return;

        LeaveRoomReq req = new LeaveRoomReq { RoomId = roomId };
        if (networkClient != null && networkClient.Send(RtsMessageId.LeaveRoomReq, req))
        {
            currentRoomId = 0UL;
            localReady = false;
            isRoomOwner = false;
            battleSceneLoadRequested = false;
            lastRoomPlayerCount = 0;
            SetRoomIdText("");
            UpdateRoomUi(null);
            ShowModeSelect(true);
            AppendStatus("Leave-room request sent.");
        }
    }

    public void ToggleReady()
    {
        if (!localReady && isRoomOwner && lastRoomPlayerCount < GetRequiredPlayersToStart())
        {
            AppendStatus("Wait for another player before readying.");
            return;
        }

        SendReady(!localReady, localReady ? "Cancel-ready request sent." : "Ready request sent.");
    }

    public void EnterBattle()
    {
        ulong roomId;
        if (!TryReadRoomId(out roomId))
            return;

        if (lastRoomPlayerCount < GetRequiredPlayersToStart())
        {
            AppendStatus("Wait for another player before starting.");
            return;
        }

        EnterBattleReq req = new EnterBattleReq { RoomId = roomId };
        if (networkClient != null && networkClient.Send(RtsMessageId.EnterBattleReq, req))
            AppendStatus("Enter-battle request sent.");
    }

    public void CopyRoomId()
    {
        if (currentRoomId == 0UL)
        {
            AppendStatus("No room id to copy.");
            return;
        }

        GUIUtility.systemCopyBuffer = currentRoomId.ToString();
        AppendStatus("Room id copied: " + currentRoomId);
    }

    private void ShowModeSelect(bool show)
    {
        SetUtilityPanels(show);
        SetPanel(onlineRoot, show);
        SetPanel(mainMenuPanel, !show);

        if (!show)
        {
            SetPanel(onlineMenuPanel, false);
            SetPanel(createRoomPanel, false);
            SetPanel(joinRoomPanel, false);
            SetPanel(roomReadyPanel, false);
            return;
        }

        SetPanel(onlineMenuPanel, show);
        SetPanel(createRoomPanel, false);
        SetPanel(joinRoomPanel, false);
        SetPanel(roomReadyPanel, false);

        if (autoConnectAndLogin && pendingAction == PendingAction.None && uid == 0UL)
        {
            pendingAction = PendingAction.LoginOnly;
            BeginPendingFlow();
        }
    }

    private void BeginPendingFlow()
    {
        if (!autoConnectAndLogin)
        {
            if (networkClient == null || !networkClient.IsConnected)
            {
                AppendStatus("Connect to the server first.");
                return;
            }

            if (uid == 0UL)
            {
                AppendStatus("Login first.");
                return;
            }

            ContinuePendingAction();
            return;
        }

        if (!EnsureConnected())
            return;

        if (!EnsureLoggedIn())
            return;

        ContinuePendingAction();
    }

    private bool EnsureConnected()
    {
        if (networkClient != null && networkClient.IsConnected)
            return true;

        ConnectToServer();
        return false;
    }

    private bool EnsureLoggedIn()
    {
        if (uid != 0UL)
            return true;

        SendLogin();
        return false;
    }

    private void ConnectToServer()
    {
        EnsureNetworkClient();

        if (networkClient == null)
        {
            AppendStatus("Network client is missing.");
            return;
        }

        int port;
        if (!int.TryParse(ReadInput(portInput, legacyPortInput).Trim(), out port))
            port = defaultPort;

        string host = ReadInput(hostInput, legacyHostInput).Trim();
        if (string.IsNullOrEmpty(host))
            host = defaultHost;

        SavePrefs();
        networkClient.Connect(host, port);
        AppendStatus("Connecting to " + host + ":" + port);
    }

    private void SendLogin()
    {
        if (waitingLogin)
            return;

        if (networkClient == null || !networkClient.IsConnected)
        {
            AppendStatus("Will login after connection succeeds.");
            return;
        }

        SavePrefs();

        string account = ReadInput(accountInput, legacyAccountInput).Trim();
        if (string.IsNullOrEmpty(account))
        {
            account = "player_" + UnityEngine.Random.Range(1000, 9999);
            SetInputText(accountInput, legacyAccountInput, account);
        }

        string token = ReadInput(tokenInput, legacyTokenInput).Trim();
        if (string.IsNullOrEmpty(token))
            token = BattleNetMode.InstanceToken; // 同机多开也保证 uid 唯一

        LoginReq req = new LoginReq
        {
            Account = account,
            Token = token,
            ClientVersion = 1
        };

        waitingLogin = networkClient.Send(RtsMessageId.LoginReq, req);
        if (waitingLogin)
        {
            uid = 0UL;
            AppendStatus("Login request sent.");
        }
    }

    private void ContinuePendingAction()
    {
        PendingAction action = pendingAction;
        pendingAction = PendingAction.None;

        if (action == PendingAction.LoginOnly)
        {
            AppendStatus("Login flow completed.");
            return;
        }

        if (action == PendingAction.CreateRoom)
            SendCreateRoom();
        else if (action == PendingAction.JoinRoom)
            SendJoinRoom();
    }

    private void SendCreateRoom()
    {
        uint maxPlayers = ReadMaxPlayers();
        string roomName = CreateAutoRoomName();

        SavePrefs();

        CreateRoomReq req = new CreateRoomReq
        {
            RoomName = roomName,
            MaxPlayers = maxPlayers
        };

        if (networkClient.Send(RtsMessageId.CreateRoomReq, req))
            AppendStatus("Create-room request sent. Waiting for room id.");
    }

    private void SendJoinRoom()
    {
        ulong roomId;
        if (!TryReadRoomId(out roomId))
            return;

        JoinRoomReq req = new JoinRoomReq { RoomId = roomId };
        if (networkClient.Send(RtsMessageId.JoinRoomReq, req))
            AppendStatus("Join-room request sent.");
    }

    private bool TryReadRoomId(out ulong roomId)
    {
        string text = ReadInput(roomIdInput, legacyRoomIdInput).Trim();
        if (string.IsNullOrEmpty(text) && currentRoomId != 0UL)
        {
            roomId = currentRoomId;
            return true;
        }

        if (!ulong.TryParse(text, out roomId) || roomId == 0UL)
        {
            AppendStatus("Enter a valid room id.");
            return false;
        }

        currentRoomId = roomId;
        return true;
    }

    private void OnConnected()
    {
        AppendStatus("Connected.");

        if (pendingAction != PendingAction.None)
            SendLogin();
    }

    private void OnDisconnected()
    {
        uid = 0UL;
        waitingLogin = false;
        localReady = false;
        isRoomOwner = false;
        pendingAction = PendingAction.None;      // 清掉待执行动作, 避免卡在"等待分配房间号"
        battleSceneLoadRequested = false;
        AppendStatus("Disconnected. 请重新连接。");
        SetReadyButtonText("Ready");
    }

    private void OnLoginRsp(LoginRsp rsp)
    {
        waitingLogin = false;

        if (rsp.Code == ErrorCode.ErrorNone)
        {
            uid = rsp.Uid;
            AppendStatus("Login ok. uid=" + uid);
            ContinuePendingAction();
            return;
        }

        uid = 0UL;
        pendingAction = PendingAction.None;
        AppendStatus("Login failed: " + FormatError(rsp.Code, rsp.Reason));
    }

    private void OnCreateRoomRsp(CreateRoomRsp rsp)
    {
        if (rsp.Code != ErrorCode.ErrorNone)
        {
            AppendStatus("Create-room failed: " + FormatError(rsp.Code, rsp.Reason));
            return;
        }

        currentRoomId = rsp.RoomId;
        localReady = false;
        isRoomOwner = true;
        battleSceneLoadRequested = false;
        lastRoomPlayerCount = 1;
        SetInputText(roomIdInput, legacyRoomIdInput, currentRoomId.ToString());
        SetRoomIdText(currentRoomId.ToString());
        SetReadyButtonText("Ready");
        ShowRoomLobby();
        UpdateRoomUi(null);
        AppendStatus("Room created. Share this room id: " + currentRoomId);
    }

    private void OnJoinRoomRsp(JoinRoomRsp rsp)
    {
        if (rsp.Code != ErrorCode.ErrorNone)
        {
            AppendStatus("Join-room failed: " + FormatError(rsp.Code, rsp.Reason));
            return;
        }

        currentRoomId = rsp.RoomId;
        localReady = false;
        isRoomOwner = false;
        battleSceneLoadRequested = false;
        lastRoomPlayerCount = GetRequiredPlayersToStart();
        SetInputText(roomIdInput, legacyRoomIdInput, currentRoomId.ToString());
        SetRoomIdText(currentRoomId.ToString());
        SetReadyButtonText("Ready");
        ShowRoomLobby();
        AppendStatus("Joined room. team=" + rsp.AssignedTeam);
    }

    private void OnRoomState(RoomStateNtf ntf)
    {
        currentRoomId = ntf.RoomId;
        lastRoomPlayerCount = ntf.Players.Count;
        SetInputText(roomIdInput, legacyRoomIdInput, currentRoomId.ToString());
        SetRoomIdText(currentRoomId.ToString());
        SyncLocalReady(ntf);
        UpdateRoomUi(ntf);
    }

    private void OnGameStart(GameStartNtf ntf)
    {
        if (currentRoomId != 0UL && ntf.RoomId != currentRoomId)
            return;

        currentRoomId = ntf.RoomId;
        AppendStatus("Game start sync. tick=" + ntf.ServerTick + ", tickRate=" + ntf.TickRate);

        if (loadBattleSceneOnGameStart)
            LoadBattleSceneOnce("Game starting.");
    }

    private void OnEnterBattleRsp(EnterBattleRsp rsp)
    {
        if (rsp.Code != ErrorCode.ErrorNone)
        {
            AppendStatus("Enter-battle failed: " + FormatError(rsp.Code, rsp.Reason));
            return;
        }

        currentRoomId = rsp.RoomId;
        SetRoomIdText(currentRoomId.ToString());
        AppendStatus("Enter-battle ok.");

        LoadBattleSceneOnce("Entering battle.");
    }

    private void UpdateRoomUi(RoomStateNtf ntf)
    {
        if (ntf == null || ntf.Players.Count == 0)
        {
            if (currentRoomId == 0UL)
            {
                SetPlayersText("Waiting for players.");
                SetLobbyState("CREATING ROOM", false);
            }
            else
            {
                StringBuilder waiting = new StringBuilder();
                waiting.Append("PLAYERS  1 / ").Append(GetRequiredPlayersToStart()).AppendLine();
                waiting.AppendLine("----------------------------------------");
                waiting.AppendLine("SLOT 01   YOU / COMMANDER   [WAITING]");
                if (uid != 0UL)
                    waiting.Append("UID ").Append(uid).AppendLine("    TEAM PLAYER");
                waiting.AppendLine();
                waiting.AppendLine("SLOT 02   OPEN");
                waiting.Append("Waiting for another commander...");
                SetPlayersText(waiting.ToString());
                SetLobbyState("WAITING FOR PLAYERS", false);
            }

            SetButtonInteractable(copyRoomIdButton, currentRoomId != 0UL);
            return;
        }

        int required = GetRequiredPlayersToStart();
        bool allPlayersReady = ntf.Players.Count >= required;
        StringBuilder builder = new StringBuilder();
        builder.Append("PLAYERS  ").Append(ntf.Players.Count).Append(" / ").Append(required).AppendLine();
        builder.AppendLine("----------------------------------------");

        for (int i = 0; i < ntf.Players.Count; ++i)
        {
            RoomPlayer player = ntf.Players[i];
            allPlayersReady &= player.Ready;
            builder.Append("SLOT ").Append((i + 1).ToString("00")).Append("   ");
            if (player.Uid == uid)
                builder.Append("YOU");
            else
                builder.Append("COMMANDER");

            builder.Append("   [").Append(player.Ready ? "READY" : "WAITING").Append("]");
            builder.AppendLine();
            builder.Append("UID ").Append(player.Uid);
            builder.Append("    TEAM ").Append(player.Team);
            builder.AppendLine();
            builder.AppendLine();
        }

        for (int i = ntf.Players.Count; i < required; ++i)
        {
            builder.Append("SLOT ").Append((i + 1).ToString("00")).AppendLine("   OPEN");
            builder.AppendLine("Waiting for another commander...");
            if (i + 1 < required)
                builder.AppendLine();
        }

        SetPlayersText(builder.ToString());
        SetLobbyState(allPlayersReady ? "BATTLE READY" :
            ntf.Players.Count >= required ? "READY CHECK" : "WAITING FOR PLAYERS", allPlayersReady);
        SetButtonInteractable(copyRoomIdButton, currentRoomId != 0UL);
    }

    private void ShowRoomLobby()
    {
        SetUtilityPanels(false);
        SetPanel(createRoomPanel, false);
        SetPanel(joinRoomPanel, false);
        SetPanel(onlineMenuPanel, false);
        SetPanel(roomReadyPanel, true);
    }

    private uint ReadMaxPlayers()
    {
        uint maxPlayers;
        string text = ReadInput(maxPlayersInput, legacyMaxPlayersInput).Trim();
        if (!uint.TryParse(text, out maxPlayers) || maxPlayers == 0U)
            maxPlayers = (uint)Mathf.Max(2, defaultMaxPlayers);

        return maxPlayers;
    }

    private string CreateAutoRoomName()
    {
        string account = ReadInput(accountInput, legacyAccountInput).Trim();
        if (string.IsNullOrEmpty(account))
            account = "player";

        return "room-" + account + "-" + DateTime.UtcNow.Ticks;
    }

    private int GetRequiredPlayersToStart()
    {
        return Mathf.Max(2, requiredPlayersToStart);
    }

    private void SyncLocalReady(RoomStateNtf ntf)
    {
        if (ntf == null)
            return;

        for (int i = 0; i < ntf.Players.Count; ++i)
        {
            RoomPlayer player = ntf.Players[i];
            if (player.Uid != uid)
                continue;

            localReady = player.Ready;
            SetReadyButtonText(localReady ? "Cancel Ready" : "Ready");
            return;
        }
    }

    private bool SendReady(bool ready, string successMessage)
    {
        ulong roomId;
        if (!TryReadRoomId(out roomId))
            return false;

        if (networkClient == null)
        {
            AppendStatus("Network client is missing.");
            return false;
        }

        bool previousReady = localReady;
        localReady = ready;

        PlayerReadyReq req = new PlayerReadyReq
        {
            RoomId = roomId,
            Ready = ready
        };

        if (!networkClient.Send(RtsMessageId.PlayerReadyReq, req))
        {
            localReady = previousReady;
            SetReadyButtonText(localReady ? "Cancel Ready" : "Ready");
            return false;
        }

        SetReadyButtonText(localReady ? "Cancel Ready" : "Ready");
        AppendStatus(successMessage);
        return true;
    }

    private void LoadBattleSceneOnce(string message)
    {
        if (battleSceneLoadRequested)
            return;

        battleSceneLoadRequested = true;
        AppendStatus(message);

        BattleNetMode.IsOnline = true; // 进入联机战斗: 世界交给服务器

        string sceneName = string.IsNullOrEmpty(battleSceneName) ? "Main" : battleSceneName;
        if (SceneManager.GetActiveScene().name != sceneName)
            SceneManager.LoadScene(sceneName);
    }

    private void FillDefaultInputs()
    {
        SetInputIfEmpty(hostInput, legacyHostInput, PlayerPrefs.GetString(HostPrefKey, defaultHost));
        SetInputIfEmpty(portInput, legacyPortInput, PlayerPrefs.GetString(PortPrefKey, defaultPort.ToString()));
        SetInputIfEmpty(accountInput, legacyAccountInput, PlayerPrefs.GetString(AccountPrefKey, "player_" + UnityEngine.Random.Range(1000, 9999)));
        SetInputIfEmpty(tokenInput, legacyTokenInput, PlayerPrefs.GetString(TokenPrefKey, "dev-token"));
        SetInputIfEmpty(roomNameInput, legacyRoomNameInput, PlayerPrefs.GetString(RoomNamePrefKey, "rts-room"));
        SetInputIfEmpty(maxPlayersInput, legacyMaxPlayersInput, "2");
    }

    private void SavePrefs()
    {
        PlayerPrefs.SetString(HostPrefKey, ReadInput(hostInput, legacyHostInput).Trim());
        PlayerPrefs.SetString(PortPrefKey, ReadInput(portInput, legacyPortInput).Trim());
        PlayerPrefs.SetString(AccountPrefKey, ReadInput(accountInput, legacyAccountInput).Trim());
        PlayerPrefs.SetString(TokenPrefKey, ReadInput(tokenInput, legacyTokenInput).Trim());
        PlayerPrefs.SetString(RoomNamePrefKey, ReadInput(roomNameInput, legacyRoomNameInput).Trim());
        PlayerPrefs.Save();
    }

    private void EnsureNetworkClient()
    {
        if (networkClient != null)
            return;

        networkClient = RtsNetworkClient.Instance;
        if (networkClient != null)
            return;

        GameObject networkObject = new GameObject("RtsNetworkClient");
        networkClient = networkObject.AddComponent<RtsNetworkClient>();
    }

    private void AutoBindMissingReferences()
    {
        if (onlineRoot == null)
            onlineRoot = FindGameObject("OnlineRoomUiRoot", "OnlineRoomRoot", "OnlineUiRoot");

        if (mainMenuPanel == null)
            mainMenuPanel = FindGameObject("MainMenuPanel", "MainButtonsPanel", "MainMenuButtons");

        if (onlineMenuPanel == null)
            onlineMenuPanel = FindGameObject("OnlineMenuPanel", "OnlineRoomPanel", "RoomMenuPanel", "LobbyMenuPanel");

        if (createRoomPanel == null)
            createRoomPanel = FindGameObject("CreateRoomPanel", "CreatePanel");

        if (joinRoomPanel == null)
            joinRoomPanel = FindGameObject("JoinRoomPanel", "JoinPanel");

        if (roomReadyPanel == null)
            roomReadyPanel = FindGameObject("RoomReadyPanel", "RoomStatePanel", "RoomInfoPanel", "LobbyPanel");

        if (connectionPanel == null)
            connectionPanel = FindGameObject("OnlineConnectionPanel");

        if (statusPanel == null)
            statusPanel = FindGameObject("OnlineStatusPanel");

        if (hostInput == null)
            hostInput = FindComponent<TMP_InputField>("HostInput", "ServerHostInput", "IpInput");
        if (portInput == null)
            portInput = FindComponent<TMP_InputField>("PortInput", "ServerPortInput");
        if (accountInput == null)
            accountInput = FindComponent<TMP_InputField>("AccountInput", "PlayerInput", "PlayerNameInput");
        if (tokenInput == null)
            tokenInput = FindComponent<TMP_InputField>("TokenInput");
        if (roomNameInput == null)
            roomNameInput = FindComponent<TMP_InputField>("RoomNameInput", "CreateRoomNameInput");
        if (maxPlayersInput == null)
            maxPlayersInput = FindComponent<TMP_InputField>("MaxPlayersInput", "RoomMaxPlayersInput");
        if (roomIdInput == null)
            roomIdInput = FindComponent<TMP_InputField>("RoomIdInput", "JoinRoomIdInput");

        if (legacyHostInput == null)
            legacyHostInput = FindComponent<InputField>("HostInput", "ServerHostInput", "IpInput");
        if (legacyPortInput == null)
            legacyPortInput = FindComponent<InputField>("PortInput", "ServerPortInput");
        if (legacyAccountInput == null)
            legacyAccountInput = FindComponent<InputField>("AccountInput", "PlayerInput", "PlayerNameInput");
        if (legacyTokenInput == null)
            legacyTokenInput = FindComponent<InputField>("TokenInput");
        if (legacyRoomNameInput == null)
            legacyRoomNameInput = FindComponent<InputField>("RoomNameInput", "CreateRoomNameInput");
        if (legacyMaxPlayersInput == null)
            legacyMaxPlayersInput = FindComponent<InputField>("MaxPlayersInput", "RoomMaxPlayersInput");
        if (legacyRoomIdInput == null)
            legacyRoomIdInput = FindComponent<InputField>("RoomIdInput", "JoinRoomIdInput");

        if (roomIdText == null)
            roomIdText = FindComponent<TextMeshProUGUI>("RoomIdText", "CurrentRoomIdText", "RoomCodeText");
        if (statusText == null)
            statusText = FindComponent<TextMeshProUGUI>("StatusText", "OnlineStatusText", "RoomStatusText");
        if (playersText == null)
            playersText = FindComponent<TextMeshProUGUI>("PlayersText", "RoomPlayersText");
        if (readyButtonText == null)
            readyButtonText = FindComponent<TextMeshProUGUI>("ReadyButtonText");

        if (legacyRoomIdText == null)
            legacyRoomIdText = FindComponent<Text>("RoomIdText", "CurrentRoomIdText", "RoomCodeText");
        if (legacyStatusText == null)
            legacyStatusText = FindComponent<Text>("StatusText", "OnlineStatusText", "RoomStatusText");
        if (legacyPlayersText == null)
            legacyPlayersText = FindComponent<Text>("PlayersText", "RoomPlayersText");
        if (legacyReadyButtonText == null)
            legacyReadyButtonText = FindComponent<Text>("ReadyButtonText");
    }

    private static string ReadInput(TMP_InputField tmpInput, InputField legacyInput)
    {
        if (tmpInput != null)
            return tmpInput.text ?? "";

        if (legacyInput != null)
            return legacyInput.text ?? "";

        return "";
    }

    private static void SetInputText(TMP_InputField tmpInput, InputField legacyInput, string value)
    {
        if (tmpInput != null)
            tmpInput.text = value;

        if (legacyInput != null)
            legacyInput.text = value;
    }

    private static void SetInputIfEmpty(TMP_InputField tmpInput, InputField legacyInput, string value)
    {
        if (!string.IsNullOrEmpty(ReadInput(tmpInput, legacyInput)))
            return;

        SetInputText(tmpInput, legacyInput, value);
    }

    private void SetRoomIdText(string roomId)
    {
        string value = string.IsNullOrEmpty(roomId) ? "--------" : roomId;
        SetText(roomIdText, legacyRoomIdText, value);
    }

    private void SetUtilityPanels(bool visible)
    {
        // 连接面板(手动 host/port)和状态日志面板属于调试 UI。
        // 正式流程自动连接固定服务器, 玩家不需要看到它们 -> 始终隐藏, 保持界面干净。
        SetPanel(connectionPanel, false);
        SetPanel(statusPanel, false);
    }

    private void SetPlayersText(string value)
    {
        SetText(playersText, legacyPlayersText, value);
    }

    private void SetReadyButtonText(string value)
    {
        SetText(readyButtonText, legacyReadyButtonText, value);
    }

    private void SetLobbyState(string value, bool canEnterBattle)
    {
        SetText(null, legacyMatchStateText, value);
        SetButtonInteractable(enterBattleButton, canEnterBattle);
    }

    private static void SetButtonInteractable(Button button, bool interactable)
    {
        if (button != null)
            button.interactable = interactable;
    }

    private void AppendStatus(string line)
    {
        statusLines.Enqueue(DateTime.Now.ToString("HH:mm:ss") + "  " + line);
        while (statusLines.Count > 7)
            statusLines.Dequeue();

        string value = string.Join("\n", statusLines.ToArray());
        SetText(statusText, legacyStatusText, value);
        Debug.Log("[RTS Room] " + line);
    }

    private static void SetText(TextMeshProUGUI tmpText, Text legacyText, string value)
    {
        if (tmpText != null)
            tmpText.text = value;

        if (legacyText != null)
            legacyText.text = value;
    }

    private static void SetPanel(GameObject panel, bool active)
    {
        if (panel != null)
            panel.SetActive(active);
    }

    private static string FormatError(ErrorCode code, string reason)
    {
        if (string.IsNullOrEmpty(reason))
            return code.ToString();

        return code + " " + reason;
    }

    private static T FindComponent<T>(params string[] names) where T : Component
    {
        GameObject obj = FindGameObject(names);
        if (obj == null)
            return null;

        return obj.GetComponentInChildren<T>(true);
    }

    private static GameObject FindGameObject(params string[] names)
    {
        Transform[] transforms = Resources.FindObjectsOfTypeAll<Transform>();
        for (int i = 0; i < transforms.Length; ++i)
        {
            GameObject obj = transforms[i].gameObject;
            if (!obj.scene.IsValid())
                continue;

            for (int nameIndex = 0; nameIndex < names.Length; ++nameIndex)
            {
                if (string.Equals(obj.name, names[nameIndex], StringComparison.OrdinalIgnoreCase))
                    return obj;
            }
        }

        return null;
    }
}
