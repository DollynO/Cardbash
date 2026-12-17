using Godot;
using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using CardBase.Scripts.PlayerScripts;
using Godot.Collections;

public partial class MainScreen : Control
{
    private const string LobbySettingsPath = "user://lobby_settings.txt";

    [Export] private Panel _mpScreen;

    [Export] private LineEdit _username;

    [Export] private LineEdit _ip_address;
    [Export] private LineEdit _port;
    [Export] private Panel _keybindingScreen;
    [Export] private Array<ButtonPrefab> _keybindingButtons;
    [Export] private Label _keybindingMessage;

    private NetworkManager _network;
    private LineEdit onlineInvite, localInvite;
    private CheckBox remember;
    private OptionButton interfaces;
    private Label status;
    private const string SavedInvite = "user://online_invite.txt";
    private int _listeningAbilitySlot = -1;

    // Called when the node enters the scene tree for the first time.
    public override void _Ready()
    {
        GetNode<BaseButton>("VBoxContainer/MapBuilder").Pressed += () => SceneManager.Instance.OpenMapBuilder();
        AbilityKeyBindings.ApplySavedBindings();
        _network = GetNode<NetworkManager>(NetworkManager.GetNetworkManagerPath());
        var grid = _port.GetParent();
        _username.MaxLength = 48;
        LineEdit Invite(string label)
        {
            grid.AddChild(new Label { Text = label, HorizontalAlignment = HorizontalAlignment.Right });
            var edit = new LineEdit { Secret = true, MaxLength = 97 };
            grid.AddChild(edit);
            return edit;
        }
        onlineInvite = Invite("Online invitation (id:key)");
        localInvite = Invite("Local invitation");
        grid.AddChild(new Label { Text = "Host interface", HorizontalAlignment = HorizontalAlignment.Right });
        interfaces = new OptionButton();
        grid.AddChild(interfaces);
        foreach (var ip in IP.GetLocalAddresses().Where(ip => IPAddress.TryParse(ip, out var a) &&
            a.AddressFamily == AddressFamily.InterNetwork && ip != "127.0.0.1").Distinct().Append("127.0.0.1"))
            interfaces.AddItem(ip);
        remember = new CheckBox { Text = "Save online key in plaintext on this computer" };

        using var saved = FileAccess.Open(SavedInvite, FileAccess.ModeFlags.Read);
        if (saved != null) { onlineInvite.Text = saved.GetLine(); remember.ButtonPressed = true; }
        remember.Toggled += enabled =>
        {
            if (!enabled && FileAccess.FileExists(SavedInvite)) DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(SavedInvite));
        };
        var form = _mpScreen.GetNode<VBoxContainer>("VBoxContainer");
        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        form.AddChild(buttons);
        form.AddChild(remember);
        form.MoveChild(remember, 1);
        form.MoveChild(buttons, 2);
        _username.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var host = grid.GetNode<ButtonPrefab>("Host");
        var join = grid.GetNode<ButtonPrefab>("Join");
        host.Reparent(buttons, false);
        join.Reparent(buttons, false);
        var online = GD.Load<PackedScene>("res://Prefabs/Buttons/green_button_big.tscn").Instantiate<ButtonPrefab>();
        buttons.AddChild(online);
        buttons.MoveChild(online, 0);
        online.SetText("Play Online");
        online.Pressed += () => Join(true);
        foreach (var control in grid.GetChildren().OfType<Control>()) control.AddThemeFontSizeOverride("font_size", 22);
        status = new Label { HorizontalAlignment = HorizontalAlignment.Center };
        form.AddChild(status);
        _network.OnConnectedToServer += OnConnectedToServer;
        LoadLobbySettings();
        UpdateKeybindingButtons();
    }

    private void _on_deck_builder_pressed()
    {
        var scene_manager = GetNode("..") as SceneManager;
        scene_manager?.LoadDeckBuilderScene();
    }

    private void _on_multiplayer_pressed()
    {
        _port.Text = "7777";
        LoadLobbySettings();
        GetNode<Control>("VBoxContainer").Hide();
        _mpScreen.Visible = true;
    }

    private void _on_keybindings_pressed()
    {
        _listeningAbilitySlot = -1;
        _keybindingScreen.Visible = true;
        UpdateKeybindingButtons();
        SetKeybindingMessage("Select an ability, then press a key or mouse button.");
    }

    private void _on_exit_pressed()
    {
        GetTree().Quit();
    }

    private void _on_cancel_mp_pressed()
    {
        status.Text = "";
        if (_network.Role != SessionRole.None) _network.DeleteClient();
        localInvite.Clear();
        if (!remember.ButtonPressed) onlineInvite.Clear();
        _port.Text = string.Empty;
        LoadLobbySettings();
        _mpScreen.Visible = false;
        GetNode<Control>("VBoxContainer").Show();
    }

    private void _on_cancel_keybindings_pressed()
    {
        _listeningAbilitySlot = -1;
        _keybindingScreen.Visible = false;
        UpdateKeybindingButtons();
    }

    private void _on_reset_keybindings_pressed()
    {
        _listeningAbilitySlot = -1;
        AbilityKeyBindings.ResetToDefaults();
        UpdateKeybindingButtons();
        SetKeybindingMessage("Ability bindings reset to defaults.");
    }

    private void _on_ability_1_key_pressed()
    {
        StartListeningForAbilityKey(0);
    }

    private void _on_ability_2_key_pressed()
    {
        StartListeningForAbilityKey(1);
    }

    private void _on_ability_3_key_pressed()
    {
        StartListeningForAbilityKey(2);
    }

    private void _on_ability_4_key_pressed()
    {
        StartListeningForAbilityKey(3);
    }

    public override void _Input(InputEvent @event)
    {
        if (_listeningAbilitySlot < 0)
        {
            return;
        }

        if (@event is InputEventKey { Pressed: true, Echo: false } keyEvent)
        {
            GetViewport().SetInputAsHandled();
            if (AbilityKeyBindings.TrySetKeyForSlot(_listeningAbilitySlot, keyEvent, out var error))
            {
                CompleteAbilityBinding();
                return;
            }

            SetKeybindingMessage(error);
            return;
        }

        if (@event is InputEventMouseButton { Pressed: true } mouseEvent)
        {
            GetViewport().SetInputAsHandled();
            if (AbilityKeyBindings.TrySetMouseButtonForSlot(_listeningAbilitySlot, mouseEvent, out var error))
            {
                CompleteAbilityBinding();
                return;
            }

            SetKeybindingMessage(error);
        }
    }

    private void _on_host_pressed()
    {
        if (!TrySetLocalUsername())
        {
            return;
        }

        if (int.TryParse(_port.Text, out int port) && _network.StartHost(port, interfaces.GetItemText(interfaces.Selected)))
        {
            status.Text = "";
            localInvite.Clear();
            if (!remember.ButtonPressed) onlineInvite.Clear();
        }
        else status.Text = "Choose a valid interface and an available UDP port.";
    }

    private void _on_join_pressed() => Join(false);

    private void Join(bool online)
    {
        if (!TrySetLocalUsername()) return;
        if (!int.TryParse(_port.Text, out int port)) { status.Text = "Enter a port from 1 to 65535."; return; }
        _network.StartClient(_ip_address.Text, port, online ? onlineInvite.Text : localInvite.Text, online);
        status.Text = _network.Notice;
    }

    public void ShowSessionNotice()
    {
        if (_network == null) return;
        GetNode<Control>("VBoxContainer").Hide();
        _mpScreen.Visible = true;
        status.Text = _network.Notice;
        localInvite.Clear();
        if (!remember.ButtonPressed) onlineInvite.Clear();
    }

    private bool TrySetLocalUsername()
    {
        var username = _username.Text.Trim();
        if (string.IsNullOrEmpty(username))
        {
            _username.Text = string.Empty;
            _username.PlaceholderText = "Username required";
            _username.GrabFocus();
            return false;
        }

        _network.LocalUsername = username;
        _username.Text = username;
        return true;
    }

    private void StartListeningForAbilityKey(int slot)
    {
        _listeningAbilitySlot = slot;
        UpdateKeybindingButtons();
        SetKeybindingMessage($"Press a new key or mouse button for Ability {slot + 1}.");
    }

    private void CompleteAbilityBinding()
    {
        var abilityNumber = _listeningAbilitySlot + 1;
        _listeningAbilitySlot = -1;
        UpdateKeybindingButtons();
        SetKeybindingMessage($"Ability {abilityNumber} binding updated.");
    }

    private void UpdateKeybindingButtons()
    {
        if (_keybindingButtons == null)
        {
            return;
        }

        for (var slot = 0; slot < _keybindingButtons.Count; slot++)
        {
            var button = _keybindingButtons[slot];
            if (button == null)
            {
                continue;
            }

            var text = _listeningAbilitySlot == slot
                ? $"Ability {slot + 1}: ..."
                : $"Ability {slot + 1}: {AbilityKeyBindings.GetBindingDisplayName(slot)}";
            button.SetText(text);
        }
    }

    private void SetKeybindingMessage(string message)
    {
        if (_keybindingMessage != null)
        {
            _keybindingMessage.Text = message;
        }
    }

    private void OnConnectedToServer()
    {
        status.Text = "";
        if (_network.Role == SessionRole.OnlineClient && remember.ButtonPressed)
        {
            using var file = FileAccess.Open(SavedInvite, FileAccess.ModeFlags.Write);
            file?.StoreLine(onlineInvite.Text);
            if (file != null && OS.GetName() == "Linux")
                FileAccess.SetUnixPermissions(SavedInvite, FileAccess.UnixPermissionFlags.ReadOwner | FileAccess.UnixPermissionFlags.WriteOwner);
        }
        localInvite.Clear();
        if (!remember.ButtonPressed) onlineInvite.Clear();
        SaveSettings(_network.LocalUsername, _network.HostIP);
    }

    private void LoadLobbySettings()
    {
        using var file = FileAccess.Open(LobbySettingsPath, FileAccess.ModeFlags.Read);
        if (file != null) { _username.Text = file.GetLine().Trim(); _ip_address.Text = file.GetLine().Trim(); }
    }

    private static void SaveSettings(string username, string ip)
    {
        if (username == null || ip == null)
        {
            return;
        }

        username = username.Trim();
        ip = ip.Trim();
        if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(ip))
        {
            return;
        }

        using var file = FileAccess.Open(LobbySettingsPath, FileAccess.ModeFlags.Write);
        file.StoreString($"{username}\n{ip}");
    }
}
