using System.Text.Json;
using Godot;
using System.Linq;

public partial class SceneManager : Node
{
    public static SceneManager Instance;

    [Export] private PackedScene MenuScene;
    [Export] private PackedScene DeckBuilderScene;
    [Export] private PackedScene LobbyScene;
    [Export] private PackedScene GameScene;

    [Export] private PackedScene WorldScene;

    private Node Menu;
    private Node DeckBuilder;
    private Node Lobby;
    private Node Game;

    // Called when the node enters the scene tree for the first time.
    public override void _Ready()
    {
        Instance = this;
        if (OS.HasFeature("dedicated_server") || OS.GetCmdlineUserArgs().Contains("--server"))
        {
            SetProcessInput(false);
            if (!Network.StartDedicated())
            {
                GD.PushError(Network.Notice);
                GetTree().Quit(1);
            }
            return;
        }
        Menu = MenuScene.Instantiate();
        LoadMenuScene();
#if TOOLS
        CardBase.Playtesting.PlaytestBridge.Attach(this);
#endif
    }

    public override void _Input(InputEvent @event)
    {
        if (@event.IsActionPressed("ToggleFullscreen"))
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowGetMode() == DisplayServer.WindowMode.ExclusiveFullscreen
                ? DisplayServer.WindowMode.Windowed
                : DisplayServer.WindowMode.ExclusiveFullscreen);
        }
    }

    [Rpc(CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void LoadMenuScene()
    {
        Remove(DeckBuilder);
        DeckBuilder?.QueueFree();
        DeckBuilder = null;
        UnloadLobby();
        UnloadGame();

        if (Menu != null && Menu.GetParent() == null)
        {
            AddChild(Menu);
        }
        if (Menu != null && Network.Notice.Length > 0) ((MainScreen)Menu).ShowSessionNotice();
    }

    [Rpc(CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void LoadDeckBuilderScene()
    {
        Remove(Menu);
        DeckBuilder = DeckBuilderScene.Instantiate();
        AddChild(DeckBuilder);
    }

    [Rpc(CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void LoadLobbyScene()
    {
        Remove(Menu);

        UnloadGame();
        if (Lobby == null)
        {
            Lobby = LobbyScene.Instantiate();
            AddChild(Lobby);
        }
        ((Control)Lobby).Show();
        Lobby.ProcessMode = ProcessModeEnum.Inherit;
        Lobby.GetNode<CanvasLayer>("CanvasLayer").Visible = !Network.Dedicated;
    }

    public void LoadGameScene(GameModeSettings gameSettings)
    {
        Rpc(MethodName.OpenMatch, JsonSerializer.Serialize(gameSettings));
    }

    internal NetworkManager Network => GetNode<NetworkManager>("NetworkManager");
    internal void RefreshLobby() { if (Lobby is LobbyManager lobby && lobby.IsVisibleInTree()) lobby.RefreshSettings(); }
    internal bool CanStart() => Lobby is LobbyManager lobby && lobby.CanStart();
    internal void ClearSessionScenes() { UnloadGame(); UnloadLobby(); }

    public void OpenMapBuilder()
    {
        Remove(Menu);
        var editor = new ArenaEditor();
        editor.Closed += () => { Remove(editor); editor.QueueFree(); AddChild(Menu); };
        AddChild(editor);
    }

    public void LeaveGame()
    {
        LoadMenuScene();
    }

    [Rpc(CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void OpenMatch(string settings)
    {
        var arena = (Lobby as LobbyManager)?.SelectedMap;
        ((Control)Lobby).Hide();
        Lobby.GetNode<CanvasLayer>("CanvasLayer").Hide();
        Lobby.ProcessMode = ProcessModeEnum.Disabled;

        var match = (Network.Dedicated ? WorldScene : GameScene).Instantiate<GameManager>();
        match.CustomArena = arena;
        match.Settings = JsonSerializer.Deserialize<GameModeSettings>(settings);
        Game = match;
        AddChild(match);
    }

    private void UnloadLobby()
    {
        Remove(Lobby);
        Lobby?.QueueFree();
        Lobby = null;
    }

    private void UnloadGame()
    {
        Remove(Game);
        Game?.QueueFree();
        Game = null;
    }

    private void Remove(Node node)
    {
        if (node?.GetParent() != null)
        {
            RemoveChild(node);
        }
    }
}
