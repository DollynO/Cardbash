using Godot;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CardBase.Scripts;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.Cards;
using CardBase.Scripts.GameSettings;
using Godot.Collections;

public partial class LobbyManager : ColorRect
{
    [Export] private TextureButton readyButton;
    [Export] private TextureButton notReadyButton;
    [Export] private TextureButton startButton;

    [Export] private OptionButton _teamSelect;
    [Export] private OptionButton _deckSelect;

    [Export] private VBoxContainer _playerListContainer;
    [Export] private PackedScene _playerSlotScene;
    [Export] private Array<LineEdit> gameSettingFields;
    [Export] private CheckBox friendlyFireToggle;
    [Export] private CheckBox chaosModeToggle;
    [Export] private CheckBox arenaPreviewToggle;
    private Array<PlayerSlot> _playerSlots = new();

    private SceneManager _sceneManager;
    private NetworkManager _network;
    private bool _subscribedToPlayerJoined;

    private Player currentPlayer;
    private Deck selectedDeck;
    private GameplayConfigEditor _configEditor;
    private readonly HashSet<long> _configSyncAcks = new();
    private string _configSyncHash = string.Empty;
    internal CheckBox EscalatingToggle { get; private set; }
    private Label sessionStatus;

    public override void _Ready()
    {
        _sceneManager = GetNode<SceneManager>("/root/Main");
        _network = GetNode<NetworkManager>(NetworkManager.GetNetworkManagerPath());
        if (_network.Authority) GameplayConfigManager.LoadHostConfig();
        notReadyButton.Disabled = !Multiplayer.IsServer();
        var grid = chaosModeToggle.GetParent();
        grid.AddChild(new Label { Text = "Escalating Draft" });
        EscalatingToggle = new CheckBox { TooltipText = "4, 3, 3, 4, 4, 5, 5 then 6 picks. Rounds 4 and 6 offer a keystone, temporarily from the catalog if needed." };
        grid.AddChild(EscalatingToggle);
        bool scoreEdited = false;
        gameSettingFields[1].TextChanged += _ => scoreEdited = true;
        EscalatingToggle.Toggled += enabled =>
        {
            if (scoreEdited) return;
            if (enabled && gameSettingFields[1].Text == "100") gameSettingFields[1].Text = "200";
            else if (!enabled && gameSettingFields[1].Text == "200") gameSettingFields[1].Text = "100";
        };
        chaosModeToggle.Disabled = !Multiplayer.IsServer();
        arenaPreviewToggle.Disabled = !Multiplayer.IsServer();
        if (Multiplayer.IsServer())
        {
            _network.OnPlayerJoined += on_player_joined;
            _network.PlayerLeft += ClearAcknowledgements;
            _subscribedToPlayerJoined = true;
            if (!_network.Dedicated) AddGameplayConfigEditor();
        }

        SetupMaps();
        if (_network.Dedicated) return;

        while (_teamSelect.ItemCount > 0)
        {
            _teamSelect.RemoveItem(0);
        }

        foreach (var color in ColorPlate.Colors)
        {
            var image = new Image();
            var dummy = new byte[20 * 20 * 3];
            image.SetData(20, 20, false, Image.Format.Rgb8, dummy);
            image.Fill(color);
            var texture = new ImageTexture();

            texture.SetImage(image);
            _teamSelect.AddIconItem(texture, string.Empty);
        }

        _deckSelect.Clear();
        if (Multiplayer.IsServer()) LoadDeckChoices();

        var header = GetNode<Control>("CanvasLayer/MarginContainer/VBoxContainer2/Header");
        var back = header.GetNode<ButtonPrefab>("Back");
        back.SetText(_network.Role == SessionRole.ListenServer ? "End Local Game" : "Leave");
        back.TooltipText = _network.Role == SessionRole.ListenServer ? "Ending this game disconnects everyone." : "Leave this session";
        var row = new HBoxContainer { OffsetLeft = 240 };
        header.AddChild(row);
        sessionStatus = new Label();
        row.AddChild(sessionStatus);
        if (_network.Role == SessionRole.ListenServer)
        {
            var copy = new Button { Text = $"Copy invite · {_network.HostIP}:{_network.Port}" };
            copy.Pressed += () => DisplayServer.ClipboardSet(_network.LocalInvite);
            row.AddChild(copy);
        }
        foreach (var field in gameSettingFields)
        {
            field.TextSubmitted += _ => Submit(false);
            field.FocusExited += () => { if (_network.IsOwner && IsVisibleInTree()) Submit(false); };
        }
        foreach (var toggle in new[] { friendlyFireToggle, chaosModeToggle, EscalatingToggle, arenaPreviewToggle })
            toggle.Toggled += _ => Submit(false);
        readyButton.Visible = false;
        foreach (var child in _playerListContainer.GetChildren())
        {
            if (child is PlayerSlot playerSlot)
            {
                _playerSlots.Add(playerSlot);
            }
        }
    }

    private void LoadDeckChoices()
    {
        var catalog = GlobalCardManager.Instance;
        catalog.LoadDecks();
        // A fresh profile can ready up without leaving the session to build a deck.
        if (!catalog.Decks.Any(deck => deck.ValidStart))
        {
            var starter = new Deck { DisplayName = "Starter deck", GUID = "starter" };
            starter.SetIcon(0);
            var preferred = new[] { AbilityIds.FireballGuid, AbilityIds.IceArrowGuid, AbilityIds.FireSlashGuid, AbilityIds.BlinkGuid };
            var cards = preferred.Concat(catalog.AbilityCards.Keys).Distinct().Where(catalog.AbilityCards.ContainsKey).Take(4).ToList();
            if (cards.Count > 0)
            {
                for (int i = 0; i < 8; i++) starter.AddCard(catalog.AbilityCards[cards[i % cards.Count]]);
                catalog.Decks.Add(starter);
            }
        }
        _deckSelect.Clear();
        foreach (var deck in GlobalCardManager.Instance.Decks)
        {
            var unavailable = deck.UnavailableCards.Count > 0;
            _deckSelect.AddItem(unavailable ? $"{deck.DisplayName} (missing cards)" : deck.Size < 8 ? $"{deck.DisplayName} (needs 8 cards)" : deck.DisplayName);
            _deckSelect.SetItemDisabled(_deckSelect.ItemCount - 1, !deck.ValidStart);
        }
        _deckSelect.Selected = -1;
        selectedDeck = null;
        EnsureDeckSelected();
    }

    public void update_ui()
    {
        startButton.Disabled = !(_network.IsOwner && AllPlayersReady && _network.Phase == SessionPhase.Lobby);
        var playerCount = _network.CurrentPlayers.Count;
        var playerList = _network.CurrentPlayers.Values.ToList();
        currentPlayer = playerList.FirstOrDefault(p => p.PlayerId == Multiplayer.GetUniqueId());

        EnsurePlayerSlotCount(playerCount);

        for (var i = 0; i < _playerSlots.Count; i++)
        {
            var slot = _playerSlots[i];
            if (i < playerCount)
            {
                slot.Visible = true;
                slot.UpdateSlotUi(playerList[i]);
            }
            else
            {
                slot.Visible = false;
            }
        }

        _teamSelect.Selected = currentPlayer?.TeamNumber ?? 0;
        EnsureDeckSelected();
        readyButton.Visible = currentPlayer?.IsReady == true;
        notReadyButton.Visible = !readyButton.Visible;
        var ownerName = _network.CurrentPlayers.TryGetValue(_network.OwnerPeerId, out var owner) ? owner.Username : "";
        sessionStatus.Text = $"Owner · {ownerName}   {_network.Notice}";
    }

    private void EnsureDeckSelected()
    {
        if (currentPlayer == null || _deckSelect.ItemCount == 0)
        {
            _deckSelect.Selected = -1;
            return;
        }

        int index = currentPlayer.SelectedDeck == null ? -1 : GetDeckIndex(currentPlayer.SelectedDeck);
        if (index < 0)
            index = Enumerable.Range(0, _deckSelect.ItemCount).FirstOrDefault(i => !_deckSelect.IsItemDisabled(i), -1);
        SelectDeck(index);
    }

    private int GetDeckIndex(Deck selectedDeck)
    {
        for (var i = 0; i < GlobalCardManager.Instance.Decks.Count; i++)
        {
            if (GlobalCardManager.Instance.Decks[i].GUID == selectedDeck.GUID)
            {
                return i;
            }
        }

        return -1;
    }

    private void SelectDeck(int index)
    {
        if (currentPlayer == null || index < 0 || index >= GlobalCardManager.Instance.Decks.Count)
        {
            return;
        }

        if (index < _deckSelect.ItemCount) _deckSelect.Selected = index;
        selectedDeck = GlobalCardManager.Instance.Decks[index];
    }

    private void EnsurePlayerSlotCount(int playerCount)
    {
        while (_playerSlots.Count < playerCount)
        {
            PlayerSlot slot = null;
            if (_playerSlotScene != null)
            {
                slot = _playerSlotScene.Instantiate<PlayerSlot>();
            }
            else if (_playerSlots.Count > 0)
            {
                slot = _playerSlots[0].Duplicate() as PlayerSlot;
            }

            if (slot == null)
            {
                GD.PrintErr("Unable to create lobby player slot.");
                return;
            }

            slot.Name = $"PlayerSlot{_playerSlots.Count + 1}";
            _playerListContainer.AddChild(slot);
            _playerSlots.Add(slot);
        }
    }

    public override void _ExitTree()
    {
        if (_network == null)
        {
            return;
        }

        if (_subscribedToPlayerJoined)
        {
            _network.OnPlayerJoined -= on_player_joined;
            _network.PlayerLeft -= ClearAcknowledgements;
            _subscribedToPlayerJoined = false;
        }
    }

    private void _on_ready_pressed() => SubmitMember(false);

    private void _on_not_ready_pressed()
    {
        if (!notReadyButton.Disabled && selectedDeck?.ValidStart == true) SubmitMember(true);
    }

    private void SubmitMember(bool ready)
    {
        if (currentPlayer != null && selectedDeck != null)
            _network.UpdateMember(_teamSelect.Selected, ready, selectedDeck.ToDict());
    }

    private void _on_start_pressed()
    {
        Submit(true);
    }

    private bool AllPlayersReady => _network.CurrentPlayers.Count > 0 && _network.CurrentPlayers.Values.All(p => p.IsReady && p.SelectedDeck?.ValidStart == true);
    internal bool CanStart() => AllPlayersReady && Multiplayer.GetPeers().All(id => _configSyncAcks.Contains(id) &&
        (_mapRevision == 0 || _mapAcks.Contains(id))) && (SelectedMap == null ||
        ArenaTiles.Spawns(SelectedMap, _network.CurrentPlayers.Count).Length >= _network.CurrentPlayers.Count);

    internal void RefreshSettings()
    {
        if (sessionStatus == null) return;
        var s = _network.Settings;
        float[] values = [s.CardsPerRound, s.PointsToWin, s.PointsOnRoundEnd, s.PointsOnKill,
            s.BattleRoyaleStartDelaySeconds, s.BattleRoyaleShrinkSpeed, s.BattleRoyaleTrueDamagePerSecond, s.PlayerLimit];
        for (int i = 0; i < values.Length; i++)
        {
            gameSettingFields[i].Editable = _network.IsOwner;
            gameSettingFields[i].Text = values[i].ToString(CultureInfo.InvariantCulture);
        }
        friendlyFireToggle.SetPressedNoSignal(s.FriendlyFire);
        EscalatingToggle.SetPressedNoSignal(s.EscalatingDraft);
        chaosModeToggle.SetPressedNoSignal(s.ChaosDraft);
        arenaPreviewToggle.SetPressedNoSignal(s.ShowArenaPreview);
        foreach (var toggle in new[] { friendlyFireToggle, chaosModeToggle, EscalatingToggle, arenaPreviewToggle })
            toggle.Disabled = !_network.IsOwner;
        _maps.Disabled = !_network.IsOwner;
        _maps.Select(acceptedMap);
        update_ui();
    }

    private void Submit(bool start)
    {
        if (!_network.IsOwner || _network.Phase != SessionPhase.Lobby) return;
        int Integer(int i) => int.TryParse(gameSettingFields[i].Text, out var value) ? value : -1;
        float Number(int i) => float.TryParse(gameSettingFields[i].Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && float.IsFinite(value) ? value : -1;
        var settings = new GameModeSettings
        {
            PlayerLimit = Integer(7),
            CardsPerRound = Integer(0),
            PointsToWin = Integer(1),
            PointsOnRoundEnd = Integer(2),
            PointsOnKill = Integer(3),
            BattleRoyaleStartDelaySeconds = Number(4),
            BattleRoyaleShrinkSpeed = Number(5),
            BattleRoyaleTrueDamagePerSecond = Number(6),
            EscalatingDraft = EscalatingToggle.ButtonPressed,
            FriendlyFire = friendlyFireToggle.ButtonPressed,
            ChaosDraft = chaosModeToggle.ButtonPressed,
            ShowArenaPreview = arenaPreviewToggle.ButtonPressed
        };
        _network.Edit(System.Text.Json.JsonSerializer.Serialize(settings), start);
    }

    private void _on_back_pressed()
    {
        if (Multiplayer.IsServer())
        {
            _network.CloseServer();
            return;
        }

        _network.DeleteClient();
        _sceneManager?.LoadMenuScene();
    }

    private void ClearAcknowledgements(long id)
    {
        _mapAcks.Remove(id);
        _configSyncAcks.Remove(id);
    }

    private void on_player_joined(long id)
    {
        SendMap(id);
        SendGameplayConfig((int)id);
    }

    private void AddGameplayConfigEditor()
    {
        var footer = startButton.GetParent<Control>();
        var configButton = new Button
        {
            Text = "Card Config",
            MouseFilter = Control.MouseFilterEnum.Stop,
            ZIndex = 10,
            AnchorLeft = 0,
            AnchorTop = 0.5f,
            AnchorRight = 0,
            AnchorBottom = 0.5f,
            OffsetLeft = 0,
            OffsetTop = -20,
            OffsetRight = 190,
            OffsetBottom = 20,
        };
        configButton.Pressed += () => _configEditor?.Open();
        footer.AddChild(configButton);

        _configEditor = new GameplayConfigEditor();
        _configEditor.ZIndex = 100;
        _configEditor.ConfigSaved += OnGameplayConfigSaved;
        GetNode<CanvasLayer>("CanvasLayer").AddChild(_configEditor);
    }

    private void OnGameplayConfigSaved()
    {
        LoadDeckChoices();
        SendGameplayConfig(Multiplayer.GetPeers());
        _network.Unready(clearDecks: true);
    }

    private void SendGameplayConfig(params int[] peers)
    {
        var json = GameplayConfigManager.GetMergedJson();
        var hash = GameplayConfigManager.ComputeHash(json);
        if (_configSyncHash != hash)
        {
            _configSyncHash = hash;
            _configSyncAcks.Clear();
        }
        foreach (var peer in peers)
            if (!_configSyncAcks.Contains(peer)) RpcId(peer, MethodName._syncGameplayConfig, json, hash);
    }

    private void _on_team_selected(int index)
    {
        _teamSelect.Selected = index;
        SubmitMember(false);
    }

    private void _on_deck_selected(int index)
    {
        SelectDeck(index);
        SubmitMember(false);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void _syncGameplayConfig(string json, string hash)
    {
        if (!GameplayConfigManager.LoadSyncedConfig(json, hash, out var error))
        {
            GD.PrintErr(error);
            return;
        }

        LoadDeckChoices();
        notReadyButton.Disabled = false;
        RpcId(1, MethodName._ackGameplayConfig, hash);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void _ackGameplayConfig(string hash)
    {
        if (_network.Phase != SessionPhase.Lobby || !_network.Permit(Multiplayer.GetRemoteSenderId(), "config", 5) || hash != _configSyncHash)
        {
            return;
        }

        _configSyncAcks.Add(Multiplayer.GetRemoteSenderId());
    }
}
