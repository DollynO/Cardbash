using CardBase.Scripts.Cards;
using Godot;

namespace CardBase.Scripts;

// Lobby records are replicated in NetworkManager's authority-only snapshots.
public partial class Player : Node
{
    public long PlayerId => int.Parse(Name);
    public string Username { get; set; }
    public bool IsReady { get; set; }
    public int TeamNumber { get; set; }
    public Deck SelectedDeck { get; set; }
}
