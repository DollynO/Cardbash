using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Mode = Godot.MultiplayerPeer.TransferModeEnum;

namespace CardBase.InputSync;

public partial class InputService : Node
{
    [Export(PropertyHint.Range, "1,65535")] public int Port { get; set; } = 7020;
    [Export] public Profile Delivery { get; set; }
    [Export(PropertyHint.Range, "1,16")] public int CommandsPerPacket { get; set; } = 4;
    [Export(PropertyHint.Range, "0,12")] public int BufferTicks { get; set; } = 2;
    [Export(PropertyHint.Range, "1,60")] public int SnapshotTicks { get; set; } = 3;

    private SceneMultiplayer scene;
    private MultiplayerPeer connection;
    private readonly Dictionary<int, Motor> states = new();
    private readonly Dictionary<int, HostTimeline<Controls>> streams = new();
    private Prediction<Motor,Controls> prediction = new();
    private string failure;
    private ulong deadline;
    public Func<Controls> Sample { get; set; }
    public IReadOnlyDictionary<int,Motor> States => states;
    public bool Hosting { get; private set; }
    public bool Active => connection != null;
    public int LocalId { get; private set; }
    public Profile Negotiated { get; private set; }
    public string Status { get; private set; } = "Offline";
    public int HostTick { get; private set; }
    public int Ack => Hosting ? HostTick : prediction.Ack;
    public int Pending => prediction.Pending;
    public int Corrections => prediction.Corrections;
    public Motor Authority => Hosting ? states[1] : prediction.Authority;

    public void Host() => Start("*", true);
    public void Join(string address) => Start(address.Trim(), false);

    private void Start(string address, bool host)
    {
        if (Active) return;
        if (CommandsPerPacket is < 1 or > 16 || BufferTicks is < 0 or > 12 || SnapshotTicks is < 1 or > 60)
        {
            Status = "Invalid input settings";
            return;
        }
        var error = Transport.Open(Delivery, address, Port, host ? 15 : 0, out connection);
        if (error != Error.Ok)
        {
            connection?.Dispose();
            connection = null;
            Status = $"Open failed {error}";
            return;
        }
        Hosting = host;
        Negotiated = Delivery;
        scene = (SceneMultiplayer)Multiplayer;
        scene.PeerConnected += Connected;
        scene.PeerDisconnected += Departed;
        scene.ConnectionFailed += Failed;
        scene.ServerDisconnected += Lost;
        scene.PeerPacket += Packet;
        scene.MultiplayerPeer = connection;
        Status = host ? "Hosting" : "Connecting";
        deadline = Time.GetTicksMsec() + 12000;
        if (host) Connected(LocalId = 1);
    }

    private void Connected(long peer)
    {
        if (!Hosting)
        {
            if (peer == 1) LocalId = scene.GetUniqueId();
            return;
        }
        if (states.Count >= 16) { scene.DisconnectPeer((int)peer); return; }
        var spawn = Enumerable.Range(0, 16).Select(i =>
            new Motor((120 + i % 4 * 240) * 127, (160 + i / 4 * 100) * 127)).First(s => !states.ContainsValue(s));
        states.Add((int)peer, spawn);
        if (peer != 1) streams.Add((int)peer, new(BufferTicks));
    }

    private void Departed(long peer)
    {
        states.Remove((int)peer);
        streams.Remove((int)peer);
    }

    private void Failed() => failure = "Connection failed";
    private void Lost() => failure = "Host disconnected";

    public void Stop()
    {
        if (!Active) return;
        scene.PeerConnected -= Connected;
        scene.PeerDisconnected -= Departed;
        scene.ConnectionFailed -= Failed;
        scene.ServerDisconnected -= Lost;
        scene.PeerPacket -= Packet;
        scene.MultiplayerPeer = null;
        connection.Close();
        connection.Dispose();
        connection = null;
        states.Clear();
        streams.Clear();
        prediction = new();
        HostTick = LocalId = 0;
        Hosting = false;
        Status = failure ?? "Offline";
        failure = null;
    }

    public override void _ExitTree()
    {
        Stop();
        Sample = null;
    }

    public void SetAuthoritativeState(int id, Motor state)
    {
        if (Hosting && states.ContainsKey(id)) states[id] = state.Clamp();
    }

    private static Motor Step(Motor motor, Controls input) => motor.Step(input);

    private void Packet(long sender, byte[] data)
    {
        if (Hosting)
        {
            if (streams.TryGetValue((int)sender, out var stream))
                Wire.Receive((int)sender, (int)sender, data, stream, Negotiated == Profile.Udp ? 16 : 1);
            return;
        }
        if (LocalId == 0 || !Wire.ReadWorld((int)sender, data, out int tick, out var mode, out var actors)
            || (mode == Profile.WebSocketTcp) != (connection is WebSocketMultiplayerPeer)
            || (HostTick > 0 && mode != Negotiated)) return;
        var local = Array.Find(actors, a => a.Id == LocalId);
        if (local.Id == 0 || !prediction.Restore(tick, local.Ack, local.State, Step)) return;
        Negotiated = mode;
        Status = "Connected";
        HostTick = tick;
        states.Clear();
        foreach (var actor in actors) states[actor.Id] = actor.Id == LocalId ? prediction.Present : actor.State;
    }

    private void Send(byte[] packet, int target, bool reliable)
    {
        var error = scene.SendBytes(packet, target, reliable ? Mode.Reliable : Mode.Unreliable);
        if (error != Error.Ok) failure = $"Send failed {error}";
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!Active) return;
        if (!Hosting && HostTick == 0 && Time.GetTicksMsec() > deadline) failure = "Connection timed out";
        if (failure != null) { Stop(); return; }
        if (Hosting)
        {
            HostTick++;
            states[1] = states[1].Step(Sample());
            foreach (var (id, stream) in streams) states[id] = states[id].Step(stream.Advance());
            if (streams.Count == 0 || HostTick % SnapshotTicks != 0) return;
            var actors = states.Select(p => new Actor(p.Key, p.Key == 1 ? HostTick : streams[p.Key].Ack, p.Value)).ToArray();
            Send(Wire.World(HostTick, Negotiated, actors), 0, Negotiated == Profile.WebSocketTcp);
            return;
        }
        if (HostTick == 0) return;
        bool udp = Negotiated == Profile.Udp;
        if (!prediction.Full)
        {
            prediction.Predict(Sample(), Step);
            states[LocalId] = prediction.Present;
        }
        else if (!udp) return;
        Send(Wire.Input(prediction.Latest, prediction.Batch(udp ? CommandsPerPacket : 1)), 1, !udp);
    }
}
