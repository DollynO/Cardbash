using Godot;

namespace CardBase.InputSync;

public static class Transport
{
    public static Error Open(Profile profile, string address, int port, int slots, out MultiplayerPeer peer)
    {
        peer = null;
        if (port is < 1 or > 65535 || string.IsNullOrWhiteSpace(address) || !System.Enum.IsDefined(profile))
            return Error.InvalidParameter;
        if (profile == Profile.WebSocketTcp)
        {
            var socket = new WebSocketMultiplayerPeer();
            peer = socket;
            string host = address.Contains(':') ? $"[{address}]" : address;
            return slots > 0 ? socket.CreateServer(port, address) : socket.CreateClient($"ws://{host}:{port}");
        }
        var enet = new ENetMultiplayerPeer();
        peer = enet;
        if (slots == 0) return enet.CreateClient(address, port);
        enet.SetBindIP(address);
        return enet.CreateServer(port, slots);
    }
}
