using CardBase.InputSync;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts;

public partial class MovementPredictionComponent : Node2D, IComponent
{
    private const int ServerPeerId = 1;

    private const double ObserverInterval = 0.05;
    private const double ObserverHeartbeat = 0.5;
    private const float ObserverSnapDistance = 96f;
    private double observerElapsed = ObserverHeartbeat;
    private Vector2 lastObserverPosition;
    private Vector2 lastObserverVelocity;
    private Vector2 interpolationStart;
    private Vector2 interpolationTarget;
    private double interpolationRemaining;

    private readonly Prediction<MovementSnapshot, Controls> prediction = new();
    private HostTimeline<Controls> stream;
    private NetworkManager Network => SceneManager.Instance.Network;
    public int Ack => Multiplayer.IsServer() ? stream.Ack : prediction.Ack;
    public int Pending => prediction.Pending;
    public MovementSnapshot Authority => prediction.Authority;

    private PlayerCharacter character;
    private PlayerInput playerInput;
    private MoveComponent moveComponent;

    private int serverTick;
    private const int StopTailTicks = 6;
    private const double OwnerHeartbeat = 0.25;
    private int neutralTicks;
    private MovementSnapshot? lastOwnerState;
    private bool repeatOwnerState;
    private double ownerElapsed;

#if TOOLS
    internal int ServerTicks => serverTick;
    public int ObserverSends { get; private set; }
#endif
    public int ReconciliationCount => prediction.Corrections;

    public IEntityComponent Parent { get; set; }

    public MovementPredictionComponent()
    {
        Name = nameof(MovementPredictionComponent);
    }

    public void SetParent(IEntityComponent component)
    {
        Parent = component;
        character = (PlayerCharacter)component;
        playerInput = character.PlayerInput;
        stream = new(Mathf.Clamp(Network.BufferTicks, 0, 12));

        if (!character.TryGetComponent(out moveComponent))
        {
            throw new System.ArgumentNullException(nameof(moveComponent));
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (moveComponent == null || character == null || playerInput == null || character.Match.Phase == MatchPhase.Loading)
        {
            return;
        }

        if (Multiplayer.IsServer())
        {
            ProcessServerMovement(delta);
            return;
        }

        if (IsLocalOwner())
        {
            ProcessClientPrediction(delta);
        }
        else if (interpolationRemaining > 0 && character.IsTargetable)
        {
            interpolationRemaining = System.Math.Max(0, interpolationRemaining - delta);
            character.GlobalPosition = interpolationStart.Lerp(interpolationTarget,
                (float)(1 - interpolationRemaining / ObserverInterval));
        }
    }

    private void ProcessClientPrediction(double delta)
    {
        if (prediction.Tick == 0) return;
        bool udp = Network.ActiveProfile == Profile.Udp;
        var controls = Sample();
        if (controls != default || character.Velocity != Vector2.Zero) neutralTicks = 0;
        if (neutralTicks >= StopTailTicks)
        {
            // Keep local physics running without creating missing sequence numbers.
            // Retry the final UDP batch until the server acknowledges the stop.
            moveComponent.ProcessMovement(delta, Vector2.Zero);
            if (!udp || prediction.Pending == 0) return;
        }
        else if (!prediction.Full)
        {
            prediction.Predict(controls, (_, input) => Simulate(input, false, prediction.Latest));
            if (controls == default) neutralTicks++;
        }
        else if (!udp) return;

        var packet = Wire.Input(prediction.Latest, prediction.Batch(udp ? Mathf.Clamp(Network.CommandsPerPacket, 1, 16) : 1));
        var error = RpcId(ServerPeerId, udp ? MethodName.SubmitMoveInput : MethodName.SubmitReliable, packet);
        if (error != Error.Ok) GD.PushWarning($"Movement send failed {error}");
    }

    private Controls Sample() => GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit
        ? default : Controls.Sample(playerInput.XDirection, playerInput.YDirection);

    private static Vector2 Direction(Controls input) => new(input.X / 127f, input.Y / 127f);

    private MovementSnapshot Simulate(Controls input, bool replay, int sequence)
    {
        moveComponent.ProcessMovement(GetPhysicsProcessDeltaTime(), Direction(input), replay);
        return moveComponent.CreateSnapshot(sequence);
    }

    private void ProcessServerMovement(double delta)
    {
        serverTick++;
        moveComponent.ProcessMovement(delta, Direction(IsLocalOwner() ? Sample() : stream.Advance()));

        ownerElapsed += delta;
        if (!IsLocalOwner() && !character.IsQueuedForDeletion() && serverTick % Mathf.Clamp(Network.SnapshotTicks, 1, 60) == 0)
        {
            var snapshot = moveComponent.CreateSnapshot(stream.Ack);
            // Expired force timers continue counting down. Compare them as zero
            // without altering the state sent for reconciliation.
            var state = snapshot with { ForceDecayTime = Mathf.Max(0, snapshot.ForceDecayTime) };
            // Keep startup at full cadence until the first input arrives. Repeat
            // the final state once at normal cadence in case its packet was lost.
            bool changed = state != lastOwnerState;
            if (stream.Ack == 0 || changed || repeatOwnerState || ownerElapsed >= OwnerHeartbeat)
            {
                SendServerSnapshot(snapshot);
                repeatOwnerState = changed;
                lastOwnerState = state;
                ownerElapsed = 0;
            }
        }

        observerElapsed += delta;
        if (observerElapsed + 1e-6 < ObserverInterval) return;
        var position = character.GlobalPosition;
        var velocity = character.Velocity;
        if (observerElapsed < ObserverHeartbeat && position == lastObserverPosition && velocity == lastObserverVelocity) return;

        observerElapsed = 0;
        lastObserverPosition = position;
        lastObserverVelocity = velocity;
        foreach (var peer in Multiplayer.GetPeers())
        {
            if (peer == character.PlayerId) continue;
#if TOOLS
            ObserverSends++;
#endif
            RpcId(peer, MethodName.ReceiveObserverMovement, position, velocity);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
    private void ReceiveObserverMovement(Vector2 position, Vector2 velocity)
    {
        if (IsLocalOwner() || !character.IsTargetable) return;
        character.Velocity = velocity;
        interpolationRemaining = 0;
        if (character.Match.Phase != MatchPhase.Combat
            || character.GlobalPosition.DistanceSquaredTo(position) > ObserverSnapDistance * ObserverSnapDistance)
        {
            character.GlobalPosition = position;
            return;
        }

        interpolationStart = character.GlobalPosition;
        interpolationTarget = position;
        interpolationRemaining = ObserverInterval;
    }

    private void SendServerSnapshot(MovementSnapshot snapshot)
    {
        RpcId(
            character.PlayerId,
            MethodName.ReceiveServerSnapshot,
            serverTick,
            snapshot.Tick,
            snapshot.Position,
            snapshot.Velocity,
            snapshot.Stun,
            snapshot.StunTime,
            snapshot.MaxStunTime,
            snapshot.Hitstun,
            snapshot.Rooted,
            snapshot.MovementDisabled,
            snapshot.ImpulseVector,
            snapshot.ForceVector,
            snapshot.ForceDecayTime,
            snapshot.RepositionPosition,
            snapshot.RepositionBlock);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable)]
    private void SubmitMoveInput(byte[] packet) => Receive(packet, true);

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SubmitReliable(byte[] packet) => Receive(packet, false);

    private void Receive(byte[] packet, bool udp)
    {
        int sender = Multiplayer.GetRemoteSenderId();
        if (Multiplayer.IsServer() && sender == character.PlayerId && udp == (Network.ActiveProfile == Profile.Udp)
            && Network.Permit(sender, "move", 180))
            Wire.Receive(sender, (int)character.PlayerId, packet, stream, udp ? 16 : 1);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
    private void ReceiveServerSnapshot(
        int hostTick,
        int tick,
        Vector2 position,
        Vector2 velocity,
        bool stun,
        float stunTime,
        float maxStunTime,
        bool hitstun,
        bool rooted,
        bool movementDisabled,
        Vector2 impulseVector,
        Vector2 forceVector,
        float forceDecayTime,
        Vector2 repositionPosition,
        bool repositionBlock)
    {
        if (Multiplayer.IsServer() || !IsLocalOwner())
        {
            return;
        }

        var snapshot = new MovementSnapshot(
            tick,
            position,
            velocity,
            stun,
            stunTime,
            maxStunTime,
            hitstun,
            rooted,
            movementDisabled,
            impulseVector,
            forceVector,
            forceDecayTime,
            repositionPosition,
            repositionBlock);

        if (!prediction.Accepts(hostTick, tick)) return;
        moveComponent.ApplySnapshot(snapshot);
        prediction.Restore(hostTick, tick, snapshot, (previous, input) => Simulate(input, true, previous.Tick + 1));
    }

    private bool IsLocalOwner()
    {
        return character.PlayerId == Multiplayer.GetUniqueId();
    }
}
