using System.Text.Json;
using Godot;

public partial class SceneManager : Node
{
    public static SceneManager Instance;

    [Export] private PackedScene MenuScene;
    [Export] private PackedScene DeckBuilderScene;
    [Export] private PackedScene LobbyScene;
    [Export] private PackedScene GameScene;

    private Node Menu;
    private Node DeckBuilder;
    private Node Lobby;
    private Node Game;

    // Called when the node enters the scene tree for the first time.
    public override void _Ready()
    {
        Instance = this;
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

        if (Menu.GetParent() == null)
        {
            AddChild(Menu);
        }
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

        Lobby ??= LobbyScene.Instantiate();
        AddChild(Lobby);
    }

    public void LoadGameScene(GameModeSettings gameSettings)
    {
        Rpc(MethodName.OpenMatch, JsonSerializer.Serialize(gameSettings));
    }

    public void LeaveGame()
    {
        UnloadGame();
        AddChild(Menu);
    }

    [Rpc(CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void OpenMatch(string settings)
    {
        UnloadLobby();

        var match = GameScene.Instantiate<GameManager>();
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
