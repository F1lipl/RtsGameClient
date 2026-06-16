using System;
using System.Collections.Generic;
using System.Text;
using Rts.V1;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class RoomDebugPanel : MonoBehaviour
{
    private static RoomDebugPanel instance;

    private RtsNetworkClient networkClient;
    private Canvas canvas;
    private InputField hostInput;
    private InputField portInput;
    private InputField accountInput;
    private InputField tokenInput;
    private InputField roomNameInput;
    private InputField maxPlayersInput;
    private InputField roomIdInput;
    private Text statusText;
    private Text roomStateText;

    private readonly Queue<string> statusLines = new Queue<string>();
    private ulong uid;
    private ulong currentRoomId;

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
        DontDestroyOnLoad(gameObject);

        networkClient = RtsNetworkClient.Instance;
        if (networkClient == null)
        {
            GameObject networkObject = new GameObject("RtsNetworkClient");
            networkClient = networkObject.AddComponent<RtsNetworkClient>();
        }

        BuildUi();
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
        networkClient.CommandFrameReceived += OnCommandFrame;
        networkClient.CommandRejectedReceived += OnCommandRejected;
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
        networkClient.CommandFrameReceived -= OnCommandFrame;
        networkClient.CommandRejectedReceived -= OnCommandRejected;
    }

    private void Update()
    {
        if (canvas != null && Input.GetKeyDown(KeyCode.F9))
            canvas.gameObject.SetActive(!canvas.gameObject.activeSelf);
    }

    private void BuildUi()
    {
        EnsureEventSystem();

        GameObject canvasObject = new GameObject("RoomDebugCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        DontDestroyOnLoad(canvasObject);

        canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 2000;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        GameObject panel = CreateUiObject("Panel", canvasObject.transform);
        Image panelImage = panel.AddComponent<Image>();
        panelImage.color = new Color(0.06f, 0.08f, 0.1f, 0.88f);

        RectTransform panelRect = panel.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0f, 1f);
        panelRect.anchorMax = new Vector2(0f, 1f);
        panelRect.pivot = new Vector2(0f, 1f);
        panelRect.anchoredPosition = new Vector2(18f, -18f);
        panelRect.sizeDelta = new Vector2(470f, 680f);

        VerticalLayoutGroup layout = panel.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(12, 12, 12, 12);
        layout.spacing = 6f;
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandHeight = false;
        layout.childForceExpandWidth = true;

        CreateTitle(panel.transform, "RTS Room Debug");
        hostInput = CreateInputRow(panel.transform, "Host", "127.0.0.1");
        portInput = CreateInputRow(panel.transform, "Port", "8888");
        accountInput = CreateInputRow(panel.transform, "Account", "player_" + UnityEngine.Random.Range(1000, 9999));
        tokenInput = CreateInputRow(panel.transform, "Token", "dev-token");
        roomNameInput = CreateInputRow(panel.transform, "Room", "test-room");
        maxPlayersInput = CreateInputRow(panel.transform, "Max", "2");
        roomIdInput = CreateInputRow(panel.transform, "RoomId", "");

        CreateButtonRow(panel.transform, new ButtonSpec("Connect", OnConnectClicked), new ButtonSpec("Login", OnLoginClicked), new ButtonSpec("Disconnect", OnDisconnectClicked));
        CreateButtonRow(panel.transform, new ButtonSpec("Create", OnCreateRoomClicked), new ButtonSpec("Join", OnJoinRoomClicked), new ButtonSpec("Leave", OnLeaveRoomClicked));
        CreateButtonRow(panel.transform, new ButtonSpec("Ready", OnReadyClicked), new ButtonSpec("Enter", OnEnterBattleClicked), new ButtonSpec("Move", OnMoveClicked));

        statusText = CreateTextBlock(panel.transform, 110f);
        roomStateText = CreateTextBlock(panel.transform, 110f);

        SetRoomState("Room state is empty.");
        AppendStatus("Ready.");
        canvasObject.SetActive(false);
    }

    private void EnsureEventSystem()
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

    private void CreateTitle(Transform parent, string title)
    {
        Text text = CreateText(parent, "Title", title, 24, TextAnchor.MiddleLeft);
        text.color = Color.white;
        LayoutElement layout = text.gameObject.AddComponent<LayoutElement>();
        layout.preferredHeight = 30f;
    }

    private InputField CreateInputRow(Transform parent, string label, string value)
    {
        GameObject row = CreateUiObject(label + "Row", parent);
        HorizontalLayoutGroup rowLayout = row.AddComponent<HorizontalLayoutGroup>();
        rowLayout.spacing = 8f;
        rowLayout.childControlHeight = true;
        rowLayout.childControlWidth = true;
        rowLayout.childForceExpandHeight = false;
        rowLayout.childForceExpandWidth = false;

        LayoutElement rowElement = row.AddComponent<LayoutElement>();
        rowElement.preferredHeight = 30f;

        Text labelText = CreateText(row.transform, label + "Label", label, 16, TextAnchor.MiddleLeft);
        LayoutElement labelLayout = labelText.gameObject.AddComponent<LayoutElement>();
        labelLayout.preferredWidth = 72f;
        labelLayout.preferredHeight = 30f;

        InputField input = CreateInput(row.transform, label + "Input", value);
        LayoutElement inputLayout = input.gameObject.AddComponent<LayoutElement>();
        inputLayout.preferredWidth = 330f;
        inputLayout.preferredHeight = 30f;

        return input;
    }

    private InputField CreateInput(Transform parent, string name, string value)
    {
        GameObject inputObject = CreateUiObject(name, parent);
        Image image = inputObject.AddComponent<Image>();
        image.color = new Color(0.92f, 0.94f, 0.96f, 0.95f);

        InputField input = inputObject.AddComponent<InputField>();
        input.text = value;

        Text text = CreateText(inputObject.transform, "Text", value, 16, TextAnchor.MiddleLeft);
        text.color = new Color(0.05f, 0.06f, 0.07f, 1f);
        RectTransform textRect = text.GetComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(8f, 4f);
        textRect.offsetMax = new Vector2(-8f, -4f);

        Text placeholder = CreateText(inputObject.transform, "Placeholder", "", 16, TextAnchor.MiddleLeft);
        placeholder.color = new Color(0.35f, 0.38f, 0.42f, 0.7f);
        RectTransform placeholderRect = placeholder.GetComponent<RectTransform>();
        placeholderRect.anchorMin = Vector2.zero;
        placeholderRect.anchorMax = Vector2.one;
        placeholderRect.offsetMin = new Vector2(8f, 4f);
        placeholderRect.offsetMax = new Vector2(-8f, -4f);

        input.textComponent = text;
        input.placeholder = placeholder;

        return input;
    }

    private void CreateButtonRow(Transform parent, params ButtonSpec[] specs)
    {
        GameObject row = CreateUiObject("ButtonRow", parent);
        HorizontalLayoutGroup rowLayout = row.AddComponent<HorizontalLayoutGroup>();
        rowLayout.spacing = 8f;
        rowLayout.childControlHeight = true;
        rowLayout.childControlWidth = true;
        rowLayout.childForceExpandHeight = false;
        rowLayout.childForceExpandWidth = true;

        LayoutElement rowElement = row.AddComponent<LayoutElement>();
        rowElement.preferredHeight = 32f;

        for (int i = 0; i < specs.Length; ++i)
        {
            Button button = CreateButton(row.transform, specs[i].Label, specs[i].Callback);
            LayoutElement buttonLayout = button.gameObject.AddComponent<LayoutElement>();
            buttonLayout.preferredHeight = 32f;
            buttonLayout.flexibleWidth = 1f;
        }
    }

    private Button CreateButton(Transform parent, string label, UnityEngine.Events.UnityAction callback)
    {
        GameObject buttonObject = CreateUiObject(label + "Button", parent);
        Image image = buttonObject.AddComponent<Image>();
        image.color = new Color(0.18f, 0.42f, 0.78f, 0.96f);

        Button button = buttonObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(callback);

        Text text = CreateText(buttonObject.transform, "Text", label, 15, TextAnchor.MiddleCenter);
        text.color = Color.white;
        RectTransform textRect = text.GetComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;

        return button;
    }

    private Text CreateTextBlock(Transform parent, float preferredHeight)
    {
        Text text = CreateText(parent, "TextBlock", "", 15, TextAnchor.UpperLeft);
        text.color = new Color(0.9f, 0.95f, 1f, 1f);
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;

        LayoutElement layout = text.gameObject.AddComponent<LayoutElement>();
        layout.preferredHeight = preferredHeight;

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
        text.color = new Color(0.82f, 0.88f, 0.94f, 1f);
        return text;
    }

    private void OnConnectClicked()
    {
        int port;
        if (!int.TryParse(portInput.text, out port))
        {
            AppendStatus("Invalid port.");
            return;
        }

        networkClient.Connect(hostInput.text.Trim(), port);
    }

    private void OnDisconnectClicked()
    {
        networkClient.Disconnect();
    }

    private void OnLoginClicked()
    {
        LoginReq req = new LoginReq
        {
            Account = accountInput.text.Trim(),
            Token = tokenInput.text.Trim(),
            ClientVersion = 1
        };

        if (string.IsNullOrEmpty(req.Account))
            req.Account = "player_" + UnityEngine.Random.Range(1000, 9999);

        networkClient.Send(RtsMessageId.LoginReq, req);
    }

    private void OnCreateRoomClicked()
    {
        uint maxPlayers;
        if (!uint.TryParse(maxPlayersInput.text, out maxPlayers))
            maxPlayers = 2;

        CreateRoomReq req = new CreateRoomReq
        {
            RoomName = roomNameInput.text.Trim(),
            MaxPlayers = maxPlayers
        };

        if (string.IsNullOrEmpty(req.RoomName))
            req.RoomName = "test-room";

        networkClient.Send(RtsMessageId.CreateRoomReq, req);
    }

    private void OnJoinRoomClicked()
    {
        ulong roomId;
        if (!TryReadRoomId(out roomId))
            return;

        JoinRoomReq req = new JoinRoomReq { RoomId = roomId };
        networkClient.Send(RtsMessageId.JoinRoomReq, req);
    }

    private void OnLeaveRoomClicked()
    {
        ulong roomId;
        if (!TryReadRoomId(out roomId))
            return;

        LeaveRoomReq req = new LeaveRoomReq { RoomId = roomId };
        networkClient.Send(RtsMessageId.LeaveRoomReq, req);
    }

    private void OnReadyClicked()
    {
        ulong roomId;
        if (!TryReadRoomId(out roomId))
            return;

        PlayerReadyReq req = new PlayerReadyReq
        {
            RoomId = roomId,
            Ready = true
        };

        networkClient.Send(RtsMessageId.PlayerReadyReq, req);
    }

    private void OnEnterBattleClicked()
    {
        ulong roomId;
        if (!TryReadRoomId(out roomId))
            return;

        EnterBattleReq req = new EnterBattleReq { RoomId = roomId };
        networkClient.Send(RtsMessageId.EnterBattleReq, req);
    }

    private void OnMoveClicked()
    {
        ulong roomId;
        if (!TryReadRoomId(out roomId))
            return;

        MoveCmd req = new MoveCmd
        {
            RoomId = roomId,
            TargetPosition = new Vec3 { X = 5f, Y = 0f, Z = 5f },
            AttackMove = false
        };
        req.ActorUnitIds.Add(1UL);

        networkClient.Send(RtsMessageId.MoveCmd, req);
    }

    private bool TryReadRoomId(out ulong roomId)
    {
        if (!ulong.TryParse(roomIdInput.text, out roomId) || roomId == 0UL)
        {
            AppendStatus("RoomId is empty.");
            return false;
        }

        currentRoomId = roomId;
        return true;
    }

    private void OnConnected()
    {
        AppendStatus("Connected.");
    }

    private void OnDisconnected()
    {
        AppendStatus("Disconnected.");
    }

    private void OnNetworkLog(string message)
    {
        AppendStatus(message);
    }

    private void OnLoginRsp(LoginRsp rsp)
    {
        if (rsp.Code == ErrorCode.ErrorNone)
        {
            uid = rsp.Uid;
            AppendStatus("Login ok. uid=" + uid);
        }
        else
        {
            AppendStatus("Login failed: " + rsp.Code + " " + rsp.Reason);
        }
    }

    private void OnCreateRoomRsp(CreateRoomRsp rsp)
    {
        if (rsp.Code == ErrorCode.ErrorNone)
        {
            currentRoomId = rsp.RoomId;
            roomIdInput.text = currentRoomId.ToString();
            AppendStatus("Create room ok. roomId=" + currentRoomId);
        }
        else
        {
            AppendStatus("Create room failed: " + rsp.Code + " " + rsp.Reason);
        }
    }

    private void OnJoinRoomRsp(JoinRoomRsp rsp)
    {
        if (rsp.Code == ErrorCode.ErrorNone)
        {
            currentRoomId = rsp.RoomId;
            roomIdInput.text = currentRoomId.ToString();
            AppendStatus("Join room ok. roomId=" + currentRoomId + ", team=" + rsp.AssignedTeam);
        }
        else
        {
            AppendStatus("Join room failed: " + rsp.Code + " " + rsp.Reason);
        }
    }

    private void OnRoomState(RoomStateNtf ntf)
    {
        currentRoomId = ntf.RoomId;
        roomIdInput.text = currentRoomId.ToString();
        SetRoomState(FormatRoomState(ntf));
        AppendStatus("Room state updated. players=" + ntf.Players.Count);
    }

    private void OnGameStart(GameStartNtf ntf)
    {
        AppendStatus("Game start. tick=" + ntf.ServerTick + ", tickRate=" + ntf.TickRate + ", seed=" + ntf.RandomSeed);
    }

    private void OnEnterBattleRsp(EnterBattleRsp rsp)
    {
        if (rsp.Code == ErrorCode.ErrorNone)
        {
            currentRoomId = rsp.RoomId;
            roomIdInput.text = currentRoomId.ToString();
            AppendStatus("Enter battle ok. tick=" + rsp.ServerTick);
        }
        else
        {
            AppendStatus("Enter battle failed: " + rsp.Code + " " + rsp.Reason);
        }
    }

    private void OnCommandFrame(CommandFrameNtf ntf)
    {
        AppendStatus("Command frame. tick=" + ntf.ServerTick + ", commands=" + ntf.Commands.Count);
    }

    private void OnCommandRejected(CommandRejectedNtf ntf)
    {
        AppendStatus("Command rejected. seq=" + ntf.ClientSeq + ", code=" + ntf.Code + ", " + ntf.Reason);
    }

    private string FormatRoomState(RoomStateNtf ntf)
    {
        StringBuilder builder = new StringBuilder();
        builder.AppendLine("Room " + ntf.RoomId);
        builder.AppendLine("Players: " + ntf.Players.Count);

        foreach (RoomPlayer player in ntf.Players)
        {
            builder.Append("uid=").Append(player.Uid);
            builder.Append(" team=").Append(player.Team);
            builder.Append(" ready=").Append(player.Ready);
            if (player.Uid == uid)
                builder.Append(" self");
            builder.AppendLine();
        }

        return builder.ToString();
    }

    private void AppendStatus(string line)
    {
        if (statusText == null)
            return;

        statusLines.Enqueue(DateTime.Now.ToString("HH:mm:ss") + "  " + line);
        while (statusLines.Count > 8)
            statusLines.Dequeue();

        statusText.text = string.Join("\n", statusLines.ToArray());
    }

    private void SetRoomState(string value)
    {
        if (roomStateText != null)
            roomStateText.text = value;
    }

    private struct ButtonSpec
    {
        public readonly string Label;
        public readonly UnityEngine.Events.UnityAction Callback;

        public ButtonSpec(string label, UnityEngine.Events.UnityAction callback)
        {
            Label = label;
            Callback = callback;
        }
    }
}
