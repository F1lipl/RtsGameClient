using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using Rts.V1;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class RoomLobbyPanel : MonoBehaviour
{
    private enum PendingAction
    {
        None,
        LoginOnly,
        CreateRoom,
        JoinRoom
    }

    private static RoomLobbyPanel instance;

    private RtsNetworkClient networkClient;
    private Button menuButtonTemplate;
    private Canvas canvas;
    private InputField hostInput;
    private InputField portInput;
    private InputField accountInput;
    private InputField tokenInput;
    private InputField roomNameInput;
    private InputField maxPlayersInput;
    private InputField roomIdInput;
    private TextMeshProUGUI connectionButtonText;
    private TextMeshProUGUI loginButtonText;
    private TextMeshProUGUI readyButtonText;
    private Text statusText;
    private Text roomSummaryText;
    private Text playersText;

    private readonly Queue<string> statusLines = new Queue<string>();
    private PendingAction pendingAction;
    private bool waitingLogin;
    private bool localReady;
    private ulong uid;
    private ulong currentRoomId;

    private const string HostPrefKey = "rts_lobby_host";
    private const string PortPrefKey = "rts_lobby_port";
    private const string AccountPrefKey = "rts_lobby_account";
    private const string TokenPrefKey = "rts_lobby_token";
    private const string RoomNamePrefKey = "rts_lobby_room_name";

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;

        networkClient = RtsNetworkClient.Instance;
        if (networkClient == null)
        {
            GameObject networkObject = new GameObject("RtsNetworkClient");
            networkClient = networkObject.AddComponent<RtsNetworkClient>();
        }
    }

    private void OnEnable()
    {
        if (networkClient == null)
            networkClient = RtsNetworkClient.Instance;

        if (networkClient == null)
            return;

        networkClient.Connected += OnConnected;
        networkClient.Disconnected += OnDisconnected;
        networkClient.LogReceived += OnNetworkLog;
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
        networkClient.LogReceived -= OnNetworkLog;
        networkClient.LoginRspReceived -= OnLoginRsp;
        networkClient.CreateRoomRspReceived -= OnCreateRoomRsp;
        networkClient.JoinRoomRspReceived -= OnJoinRoomRsp;
        networkClient.RoomStateReceived -= OnRoomState;
        networkClient.GameStartReceived -= OnGameStart;
        networkClient.EnterBattleRspReceived -= OnEnterBattleRsp;
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;
    }

    private void Update()
    {
        if (canvas != null && Input.GetKeyDown(KeyCode.F8))
            canvas.gameObject.SetActive(!canvas.gameObject.activeSelf);
    }

    public void Initialize(Button buttonTemplate)
    {
        menuButtonTemplate = buttonTemplate;

        if (canvas == null)
            BuildUi();

        UpdateConnectionUi();
        UpdateRoomUi(null);
        AppendStatus("Lobby ready.");
    }

    public void Show()
    {
        if (canvas == null)
            BuildUi();

        canvas.gameObject.SetActive(true);
    }

    public void Hide()
    {
        if (canvas != null)
            canvas.gameObject.SetActive(false);
    }

    private void BuildUi()
    {
        if (canvas != null)
            return;

        EnsureEventSystem();

        GameObject canvasObject = new GameObject("RoomLobbyCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));

        canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1800;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        GameObject shade = CreateUiObject("Shade", canvasObject.transform);
        Image shadeImage = shade.AddComponent<Image>();
        shadeImage.color = new Color(0.02f, 0.025f, 0.012f, 0.72f);
        Stretch(shade.GetComponent<RectTransform>());

        GameObject panel = CreateUiObject("LobbyPanel", shade.transform);
        Image panelImage = panel.AddComponent<Image>();
        panelImage.color = new Color(0.10f, 0.075f, 0.045f, 0.95f);

        RectTransform panelRect = panel.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0.5f, 0.5f);
        panelRect.anchorMax = new Vector2(0.5f, 0.5f);
        panelRect.pivot = new Vector2(0.5f, 0.5f);
        panelRect.sizeDelta = new Vector2(860f, 620f);
        panelRect.anchoredPosition = Vector2.zero;

        VerticalLayoutGroup panelLayout = panel.AddComponent<VerticalLayoutGroup>();
        panelLayout.padding = new RectOffset(24, 24, 20, 22);
        panelLayout.spacing = 16f;
        panelLayout.childControlHeight = true;
        panelLayout.childControlWidth = true;
        panelLayout.childForceExpandHeight = false;
        panelLayout.childForceExpandWidth = true;

        BuildHeader(panel.transform);

        GameObject body = CreateUiObject("Body", panel.transform);
        HorizontalLayoutGroup bodyLayout = body.AddComponent<HorizontalLayoutGroup>();
        bodyLayout.spacing = 16f;
        bodyLayout.childControlHeight = true;
        bodyLayout.childControlWidth = true;
        bodyLayout.childForceExpandHeight = true;
        bodyLayout.childForceExpandWidth = true;
        LayoutElement bodyLayoutElement = body.AddComponent<LayoutElement>();
        bodyLayoutElement.flexibleHeight = 1f;

        GameObject left = CreateSection(body.transform, "Connection");
        LayoutElement leftLayout = left.AddComponent<LayoutElement>();
        leftLayout.preferredWidth = 380f;
        leftLayout.flexibleWidth = 1f;

        hostInput = CreateInputRow(left.transform, "Host", PlayerPrefs.GetString(HostPrefKey, "127.0.0.1"));
        portInput = CreateInputRow(left.transform, "Port", PlayerPrefs.GetString(PortPrefKey, "8888"));
        portInput.contentType = InputField.ContentType.IntegerNumber;
        accountInput = CreateInputRow(left.transform, "Account", PlayerPrefs.GetString(AccountPrefKey, "player_" + UnityEngine.Random.Range(1000, 9999)));
        tokenInput = CreateInputRow(left.transform, "Token", PlayerPrefs.GetString(TokenPrefKey, "dev-token"));

        CreateButtonRow(left.transform,
            new ButtonSpec("Connect", OnConnectionClicked, value => connectionButtonText = value),
            new ButtonSpec("Login", OnLoginClicked, value => loginButtonText = value));

        CreateDivider(left.transform);

        Text roomHeader = CreateText(left.transform, "RoomHeader", "Room", 20, TextAnchor.MiddleLeft);
        roomHeader.color = new Color(0.78f, 0.58f, 0.42f, 1f);
        LayoutElement roomHeaderLayout = roomHeader.gameObject.AddComponent<LayoutElement>();
        roomHeaderLayout.preferredHeight = 28f;

        roomNameInput = CreateInputRow(left.transform, "Name", PlayerPrefs.GetString(RoomNamePrefKey, "test-room"));
        maxPlayersInput = CreateInputRow(left.transform, "Max", "2");
        maxPlayersInput.contentType = InputField.ContentType.IntegerNumber;
        roomIdInput = CreateInputRow(left.transform, "Room ID", "");
        roomIdInput.contentType = InputField.ContentType.IntegerNumber;

        CreateButtonRow(left.transform,
            new ButtonSpec("Create Room", OnCreateRoomClicked),
            new ButtonSpec("Join Room", OnJoinRoomClicked));
        CreateButtonRow(left.transform,
            new ButtonSpec("Leave", OnLeaveRoomClicked),
            new ButtonSpec("Ready", OnReadyClicked, value => readyButtonText = value),
            new ButtonSpec("Enter Battle", OnEnterBattleClicked));

        GameObject right = CreateSection(body.transform, "Room State");
        LayoutElement rightLayout = right.AddComponent<LayoutElement>();
        rightLayout.preferredWidth = 360f;
        rightLayout.flexibleWidth = 1f;

        roomSummaryText = CreateTextBlock(right.transform, 70f);
        playersText = CreateTextBlock(right.transform, 250f);

        CreateDivider(right.transform);
        Text statusHeader = CreateText(right.transform, "StatusHeader", "Status", 20, TextAnchor.MiddleLeft);
        statusHeader.color = new Color(0.78f, 0.58f, 0.42f, 1f);
        LayoutElement statusHeaderLayout = statusHeader.gameObject.AddComponent<LayoutElement>();
        statusHeaderLayout.preferredHeight = 28f;

        statusText = CreateTextBlock(right.transform, 150f);
        canvasObject.SetActive(false);
    }

    private void BuildHeader(Transform parent)
    {
        GameObject header = CreateUiObject("Header", parent);
        HorizontalLayoutGroup layout = header.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 12f;
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandHeight = false;
        layout.childForceExpandWidth = false;

        LayoutElement headerLayout = header.AddComponent<LayoutElement>();
        headerLayout.preferredHeight = 54f;

        GameObject titleStack = CreateUiObject("TitleStack", header.transform);
        VerticalLayoutGroup titleLayout = titleStack.AddComponent<VerticalLayoutGroup>();
        titleLayout.spacing = 0f;
        titleLayout.childControlHeight = true;
        titleLayout.childControlWidth = true;
        titleLayout.childForceExpandHeight = false;
        titleLayout.childForceExpandWidth = true;
        LayoutElement titleStackLayout = titleStack.AddComponent<LayoutElement>();
        titleStackLayout.flexibleWidth = 1f;

        Text title = CreateText(titleStack.transform, "Title", "Online Room", 30, TextAnchor.MiddleLeft);
        title.color = new Color(0.78f, 0.58f, 0.42f, 1f);
        LayoutElement titleLayoutElement = title.gameObject.AddComponent<LayoutElement>();
        titleLayoutElement.preferredHeight = 34f;

        Text subtitle = CreateText(titleStack.transform, "Subtitle", "Create a match, join by room id, ready up, then enter battle.", 14, TextAnchor.MiddleLeft);
        subtitle.color = new Color(0.62f, 0.50f, 0.40f, 1f);
        LayoutElement subtitleLayout = subtitle.gameObject.AddComponent<LayoutElement>();
        subtitleLayout.preferredHeight = 20f;

        TextMeshProUGUI closeButtonText;
        Button closeButton = CreateButton(header.transform, "Back", OnHideClicked, new Color(0.36f, 0.22f, 0.12f, 0.96f), out closeButtonText);
        LayoutElement closeLayout = closeButton.gameObject.AddComponent<LayoutElement>();
        closeLayout.preferredWidth = 96f;
        closeLayout.preferredHeight = 42f;
    }

    private GameObject CreateSection(Transform parent, string title)
    {
        GameObject section = CreateUiObject(title.Replace(" ", "") + "Section", parent);
        Image image = section.AddComponent<Image>();
        image.color = new Color(0.065f, 0.052f, 0.035f, 0.92f);

        VerticalLayoutGroup layout = section.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(16, 16, 14, 16);
        layout.spacing = 10f;
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandHeight = false;
        layout.childForceExpandWidth = true;

        Text header = CreateText(section.transform, title + "Title", title, 20, TextAnchor.MiddleLeft);
        header.color = new Color(0.78f, 0.58f, 0.42f, 1f);
        LayoutElement headerLayout = header.gameObject.AddComponent<LayoutElement>();
        headerLayout.preferredHeight = 28f;

        return section;
    }

    private InputField CreateInputRow(Transform parent, string label, string value)
    {
        GameObject row = CreateUiObject(label + "Row", parent);
        HorizontalLayoutGroup rowLayout = row.AddComponent<HorizontalLayoutGroup>();
        rowLayout.spacing = 10f;
        rowLayout.childControlHeight = true;
        rowLayout.childControlWidth = true;
        rowLayout.childForceExpandHeight = false;
        rowLayout.childForceExpandWidth = false;

        LayoutElement rowElement = row.AddComponent<LayoutElement>();
        rowElement.preferredHeight = 38f;

        Text labelText = CreateText(row.transform, label + "Label", label, 15, TextAnchor.MiddleLeft);
        labelText.color = new Color(0.72f, 0.58f, 0.46f, 1f);
        LayoutElement labelLayout = labelText.gameObject.AddComponent<LayoutElement>();
        labelLayout.preferredWidth = 86f;
        labelLayout.preferredHeight = 38f;

        InputField input = CreateInput(row.transform, label + "Input", value);
        LayoutElement inputLayout = input.gameObject.AddComponent<LayoutElement>();
        inputLayout.flexibleWidth = 1f;
        inputLayout.preferredHeight = 38f;

        return input;
    }

    private InputField CreateInput(Transform parent, string name, string value)
    {
        GameObject inputObject = CreateUiObject(name, parent);
        Image image = inputObject.AddComponent<Image>();
        image.color = new Color(0.14f, 0.11f, 0.08f, 0.98f);

        InputField input = inputObject.AddComponent<InputField>();
        input.text = value;

        Text text = CreateText(inputObject.transform, "Text", value, 16, TextAnchor.MiddleLeft);
        text.color = new Color(0.86f, 0.72f, 0.58f, 1f);
        StretchWithPadding(text.GetComponent<RectTransform>(), 10f, 4f, 10f, 4f);

        Text placeholder = CreateText(inputObject.transform, "Placeholder", "", 16, TextAnchor.MiddleLeft);
        placeholder.color = new Color(0.55f, 0.45f, 0.36f, 0.7f);
        StretchWithPadding(placeholder.GetComponent<RectTransform>(), 10f, 4f, 10f, 4f);

        input.textComponent = text;
        input.placeholder = placeholder;

        return input;
    }

    private void CreateButtonRow(Transform parent, params ButtonSpec[] specs)
    {
        GameObject row = CreateUiObject("ButtonRow", parent);
        HorizontalLayoutGroup rowLayout = row.AddComponent<HorizontalLayoutGroup>();
        rowLayout.spacing = 10f;
        rowLayout.childControlHeight = true;
        rowLayout.childControlWidth = true;
        rowLayout.childForceExpandHeight = false;
        rowLayout.childForceExpandWidth = true;

        LayoutElement rowElement = row.AddComponent<LayoutElement>();
        rowElement.preferredHeight = 40f;

        for (int i = 0; i < specs.Length; ++i)
        {
            TextMeshProUGUI buttonText;
            Button button = CreateButton(row.transform, specs[i].Label, specs[i].Callback, specs[i].Color, out buttonText);
            if (specs[i].TextSink != null)
                specs[i].TextSink(buttonText);

            LayoutElement buttonLayout = button.gameObject.AddComponent<LayoutElement>();
            buttonLayout.preferredHeight = 40f;
            buttonLayout.flexibleWidth = 1f;
        }
    }

    private Button CreateButton(Transform parent, string label, UnityEngine.Events.UnityAction callback, Color color, out TextMeshProUGUI text)
    {
        GameObject buttonObject = CreateUiObject(label.Replace(" ", "") + "Button", parent);
        Image image = buttonObject.AddComponent<Image>();
        Image templateImage = menuButtonTemplate != null ? menuButtonTemplate.GetComponent<Image>() : null;
        if (templateImage != null)
        {
            image.sprite = templateImage.sprite;
            image.type = templateImage.type;
            image.color = templateImage.color;
            image.material = templateImage.material;
            image.preserveAspect = templateImage.preserveAspect;
            image.fillCenter = templateImage.fillCenter;
            image.pixelsPerUnitMultiplier = templateImage.pixelsPerUnitMultiplier;
        }
        else
        {
            image.color = color;
        }

        Button button = buttonObject.AddComponent<Button>();
        button.targetGraphic = image;
        if (menuButtonTemplate != null)
        {
            button.transition = menuButtonTemplate.transition;
            button.colors = menuButtonTemplate.colors;
            button.spriteState = menuButtonTemplate.spriteState;
        }
        button.onClick.AddListener(callback);

        text = CreateButtonText(buttonObject.transform, label);
        Stretch(text.GetComponent<RectTransform>());

        return button;
    }

    private TextMeshProUGUI CreateButtonText(Transform parent, string value)
    {
        GameObject textObject = CreateUiObject("Text", parent);
        TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
        TextMeshProUGUI templateText = menuButtonTemplate != null ? menuButtonTemplate.GetComponentInChildren<TextMeshProUGUI>(true) : null;

        if (templateText != null)
        {
            text.font = templateText.font;
            text.fontSharedMaterial = templateText.fontSharedMaterial;
            text.fontSize = Mathf.Max(20f, templateText.fontSize * 0.72f);
            text.fontSizeMin = templateText.fontSizeMin;
            text.fontSizeMax = templateText.fontSizeMax;
            text.enableAutoSizing = templateText.enableAutoSizing;
            text.color = templateText.color;
            text.alignment = templateText.alignment;
            text.fontStyle = templateText.fontStyle;
            text.characterSpacing = templateText.characterSpacing;
        }
        else
        {
            text.fontSize = 20f;
            text.color = new Color(0.83f, 0.70f, 0.62f, 1f);
            text.alignment = TextAlignmentOptions.Center;
        }

        text.text = value;
        return text;
    }

    private Text CreateTextBlock(Transform parent, float preferredHeight)
    {
        GameObject block = CreateUiObject("TextBlockFrame", parent);
        Image image = block.AddComponent<Image>();
        image.color = new Color(0.035f, 0.04f, 0.022f, 0.88f);

        LayoutElement blockLayout = block.AddComponent<LayoutElement>();
        blockLayout.preferredHeight = preferredHeight;
        blockLayout.flexibleHeight = 0f;

        Text text = CreateText(block.transform, "Text", "", 15, TextAnchor.UpperLeft);
        text.color = new Color(0.82f, 0.68f, 0.54f, 1f);
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        StretchWithPadding(text.GetComponent<RectTransform>(), 12f, 10f, 12f, 10f);

        return text;
    }

    private Text CreateText(Transform parent, string name, string value, int fontSize, TextAnchor anchor)
    {
        GameObject textObject = CreateUiObject(name, parent);
        Text text = textObject.AddComponent<Text>();
        text.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        text.fontSize = fontSize;
        text.alignment = anchor;
        text.text = value;
        text.color = new Color(0.78f, 0.62f, 0.48f, 1f);
        return text;
    }

    private void CreateDivider(Transform parent)
    {
        GameObject line = CreateUiObject("Divider", parent);
        Image image = line.AddComponent<Image>();
        image.color = new Color(0.78f, 0.58f, 0.42f, 0.28f);

        LayoutElement layout = line.AddComponent<LayoutElement>();
        layout.preferredHeight = 1f;
    }

    private void OnConnectionClicked()
    {
        if (networkClient != null && networkClient.IsConnected)
        {
            pendingAction = PendingAction.None;
            waitingLogin = false;
            localReady = false;
            uid = 0UL;
            networkClient.Disconnect();
            UpdateConnectionUi();
            return;
        }

        ConnectToServer();
    }

    private void OnLoginClicked()
    {
        pendingAction = PendingAction.LoginOnly;
        if (!EnsureConnected())
            return;

        if (uid == 0UL)
            SendLogin();
        else
            AppendStatus("Already logged in. uid=" + uid);
    }

    private void OnCreateRoomClicked()
    {
        pendingAction = PendingAction.CreateRoom;
        if (!EnsureConnected() || !EnsureLoggedIn())
            return;

        ContinuePendingAction();
    }

    private void OnJoinRoomClicked()
    {
        pendingAction = PendingAction.JoinRoom;
        if (!EnsureConnected() || !EnsureLoggedIn())
            return;

        ContinuePendingAction();
    }

    private void OnLeaveRoomClicked()
    {
        ulong roomId;
        if (!TryReadRoomId(out roomId))
            return;

        LeaveRoomReq req = new LeaveRoomReq { RoomId = roomId };
        if (networkClient.Send(RtsMessageId.LeaveRoomReq, req))
        {
            currentRoomId = 0UL;
            localReady = false;
            UpdateRoomUi(null);
            AppendStatus("Leave room sent.");
        }
    }

    private void OnReadyClicked()
    {
        ulong roomId;
        if (!TryReadRoomId(out roomId))
            return;

        localReady = !localReady;
        PlayerReadyReq req = new PlayerReadyReq
        {
            RoomId = roomId,
            Ready = localReady
        };

        if (networkClient.Send(RtsMessageId.PlayerReadyReq, req))
        {
            UpdateConnectionUi();
            AppendStatus(localReady ? "Ready sent." : "Cancel ready sent.");
        }
    }

    private void OnEnterBattleClicked()
    {
        ulong roomId;
        if (!TryReadRoomId(out roomId))
            return;

        EnterBattleReq req = new EnterBattleReq { RoomId = roomId };
        if (networkClient.Send(RtsMessageId.EnterBattleReq, req))
            AppendStatus("Enter battle sent.");
    }

    private void OnHideClicked()
    {
        if (canvas != null)
            canvas.gameObject.SetActive(false);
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
        if (networkClient == null)
        {
            AppendStatus("Network client is missing.");
            return;
        }

        int port;
        if (!int.TryParse(portInput.text, out port))
        {
            AppendStatus("Invalid port.");
            return;
        }

        SavePrefs();
        networkClient.Connect(hostInput.text.Trim(), port);
        UpdateConnectionUi();
    }

    private void SendLogin()
    {
        if (waitingLogin)
            return;

        if (networkClient == null || !networkClient.IsConnected)
        {
            AppendStatus("Connect before login.");
            return;
        }

        SavePrefs();

        string account = accountInput.text.Trim();
        if (string.IsNullOrEmpty(account))
        {
            account = "player_" + UnityEngine.Random.Range(1000, 9999);
            accountInput.text = account;
        }

        LoginReq req = new LoginReq
        {
            Account = account,
            Token = tokenInput.text.Trim(),
            ClientVersion = 1
        };

        waitingLogin = networkClient.Send(RtsMessageId.LoginReq, req);
        if (waitingLogin)
        {
            uid = 0UL;
            AppendStatus("Login sent.");
        }
    }

    private void ContinuePendingAction()
    {
        if (!EnsureLoggedIn())
            return;

        PendingAction action = pendingAction;
        pendingAction = PendingAction.None;

        if (action == PendingAction.LoginOnly)
            AppendStatus("Login flow completed.");
        else if (action == PendingAction.CreateRoom)
            SendCreateRoom();
        else if (action == PendingAction.JoinRoom)
            SendJoinRoom();
    }

    private void SendCreateRoom()
    {
        uint maxPlayers;
        if (!uint.TryParse(maxPlayersInput.text, out maxPlayers) || maxPlayers == 0U)
            maxPlayers = 2U;

        string roomName = roomNameInput.text.Trim();
        if (string.IsNullOrEmpty(roomName))
        {
            roomName = "test-room";
            roomNameInput.text = roomName;
        }

        SavePrefs();

        CreateRoomReq req = new CreateRoomReq
        {
            RoomName = roomName,
            MaxPlayers = maxPlayers
        };

        if (networkClient.Send(RtsMessageId.CreateRoomReq, req))
            AppendStatus("Create room sent.");
    }

    private void SendJoinRoom()
    {
        ulong roomId;
        if (!TryReadRoomId(out roomId))
            return;

        JoinRoomReq req = new JoinRoomReq { RoomId = roomId };
        if (networkClient.Send(RtsMessageId.JoinRoomReq, req))
            AppendStatus("Join room sent.");
    }

    private bool TryReadRoomId(out ulong roomId)
    {
        if (!ulong.TryParse(roomIdInput.text.Trim(), out roomId) || roomId == 0UL)
        {
            AppendStatus("Room ID is empty.");
            return false;
        }

        currentRoomId = roomId;
        return true;
    }

    private void OnConnected()
    {
        AppendStatus("Connected.");
        UpdateConnectionUi();

        if (pendingAction != PendingAction.None)
            ContinuePendingAction();
    }

    private void OnDisconnected()
    {
        uid = 0UL;
        waitingLogin = false;
        localReady = false;
        AppendStatus("Disconnected.");
        UpdateConnectionUi();
    }

    private void OnNetworkLog(string message)
    {
        AppendStatus(message);
        UpdateConnectionUi();
    }

    private void OnLoginRsp(LoginRsp rsp)
    {
        waitingLogin = false;

        if (rsp.Code == ErrorCode.ErrorNone)
        {
            uid = rsp.Uid;
            AppendStatus("Login ok. uid=" + uid);
            UpdateConnectionUi();
            ContinuePendingAction();
        }
        else
        {
            uid = 0UL;
            pendingAction = PendingAction.None;
            AppendStatus("Login failed: " + FormatError(rsp.Code, rsp.Reason));
            UpdateConnectionUi();
        }
    }

    private void OnCreateRoomRsp(CreateRoomRsp rsp)
    {
        if (rsp.Code == ErrorCode.ErrorNone)
        {
            currentRoomId = rsp.RoomId;
            roomIdInput.text = currentRoomId.ToString();
            localReady = false;
            AppendStatus("Room created. id=" + currentRoomId);
            UpdateConnectionUi();
        }
        else
        {
            AppendStatus("Create failed: " + FormatError(rsp.Code, rsp.Reason));
        }
    }

    private void OnJoinRoomRsp(JoinRoomRsp rsp)
    {
        if (rsp.Code == ErrorCode.ErrorNone)
        {
            currentRoomId = rsp.RoomId;
            roomIdInput.text = currentRoomId.ToString();
            localReady = false;
            AppendStatus("Joined room. id=" + currentRoomId + ", team=" + rsp.AssignedTeam);
            UpdateConnectionUi();
        }
        else
        {
            AppendStatus("Join failed: " + FormatError(rsp.Code, rsp.Reason));
        }
    }

    private void OnRoomState(RoomStateNtf ntf)
    {
        currentRoomId = ntf.RoomId;
        roomIdInput.text = currentRoomId.ToString();
        UpdateRoomUi(ntf);
        UpdateConnectionUi();
        AppendStatus("Room state updated. players=" + ntf.Players.Count);
    }

    private void OnGameStart(GameStartNtf ntf)
    {
        AppendStatus("Game started. tick=" + ntf.ServerTick + ", rate=" + ntf.TickRate);
    }

    private void OnEnterBattleRsp(EnterBattleRsp rsp)
    {
        if (rsp.Code != ErrorCode.ErrorNone)
        {
            AppendStatus("Enter battle failed: " + FormatError(rsp.Code, rsp.Reason));
            return;
        }

        currentRoomId = rsp.RoomId;
        roomIdInput.text = currentRoomId.ToString();
        AppendStatus("Enter battle ok. tick=" + rsp.ServerTick);

        if (canvas != null)
            canvas.gameObject.SetActive(false);

        BattleNetMode.IsOnline = true; // 进入联机战斗: 世界交给服务器

        if (SceneManager.GetActiveScene().name != "Main")
            SceneManager.LoadScene("Main");
    }

    private void UpdateConnectionUi()
    {
        bool connected = networkClient != null && networkClient.IsConnected;

        if (connectionButtonText != null)
            connectionButtonText.text = connected ? "Disconnect" : "Connect";

        if (loginButtonText != null)
            loginButtonText.text = uid == 0UL ? "Login" : "Logged In";

        if (readyButtonText != null)
            readyButtonText.text = localReady ? "Cancel Ready" : "Ready";
    }

    private void UpdateRoomUi(RoomStateNtf ntf)
    {
        if (roomSummaryText != null)
        {
            if (ntf == null || ntf.RoomId == 0UL)
                roomSummaryText.text = "No active room.";
            else
                roomSummaryText.text = "Room " + ntf.RoomId + "\nPlayers " + ntf.Players.Count;
        }

        if (playersText == null)
            return;

        if (ntf == null || ntf.Players.Count == 0)
        {
            playersText.text = "Waiting for room state.";
            return;
        }

        StringBuilder builder = new StringBuilder();
        for (int i = 0; i < ntf.Players.Count; ++i)
        {
            RoomPlayer player = ntf.Players[i];
            builder.Append(player.Uid == uid ? "* " : "  ");
            builder.Append("uid=").Append(player.Uid);
            builder.Append("  team=").Append(player.Team);
            builder.Append("  ").Append(player.Ready ? "ready" : "waiting");
            builder.AppendLine();
        }

        playersText.text = builder.ToString();
    }

    private void AppendStatus(string line)
    {
        if (statusText == null)
            return;

        statusLines.Enqueue(DateTime.Now.ToString("HH:mm:ss") + "  " + line);
        while (statusLines.Count > 7)
            statusLines.Dequeue();

        statusText.text = string.Join("\n", statusLines.ToArray());
    }

    private void SavePrefs()
    {
        PlayerPrefs.SetString(HostPrefKey, hostInput.text.Trim());
        PlayerPrefs.SetString(PortPrefKey, portInput.text.Trim());
        PlayerPrefs.SetString(AccountPrefKey, accountInput.text.Trim());
        PlayerPrefs.SetString(TokenPrefKey, tokenInput.text.Trim());
        PlayerPrefs.SetString(RoomNamePrefKey, roomNameInput.text.Trim());
        PlayerPrefs.Save();
    }

    private static string FormatError(ErrorCode code, string reason)
    {
        if (string.IsNullOrEmpty(reason))
            return code.ToString();

        return code + " " + reason;
    }

    private static void EnsureEventSystem()
    {
        if (UnityEngine.Object.FindObjectOfType<EventSystem>() != null)
            return;

        GameObject eventSystemObject = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
        DontDestroyOnLoad(eventSystemObject);
    }

    private static GameObject CreateUiObject(string name, Transform parent)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform));
        obj.transform.SetParent(parent, false);
        return obj;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static void StretchWithPadding(RectTransform rect, float left, float top, float right, float bottom)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(left, bottom);
        rect.offsetMax = new Vector2(-right, -top);
    }

    private struct ButtonSpec
    {
        public readonly string Label;
        public readonly UnityEngine.Events.UnityAction Callback;
        public readonly Color Color;
        public readonly Action<TextMeshProUGUI> TextSink;

        public ButtonSpec(string label, UnityEngine.Events.UnityAction callback)
            : this(label, callback, new Color(0.36f, 0.22f, 0.12f, 0.96f), null)
        {
        }

        public ButtonSpec(string label, UnityEngine.Events.UnityAction callback, Action<TextMeshProUGUI> textSink)
            : this(label, callback, new Color(0.36f, 0.22f, 0.12f, 0.96f), textSink)
        {
        }

        private ButtonSpec(string label, UnityEngine.Events.UnityAction callback, Color color, Action<TextMeshProUGUI> textSink)
        {
            Label = label;
            Callback = callback;
            Color = color;
            TextSink = textSink;
        }
    }
}
