using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts;

public partial class MovementPredictionComponent : Node2D, IComponent
{
    private const int ServerPeerId = 1;

    [Export]
    private float positionCorrectionThreshold = 2.0f;

    [Export]
    private float velocityCorrectionThreshold = 2.0f;

    [Export]
    private float stunTimeCorrectionThreshold = 0.05f;

    [Export]
    private int snapshotIntervalTicks = 1;

    [Export]
    private int maxStoredClientTicks = 256;

    private const double ObserverInterval = 0.05;
    private const double ObserverHeartbeat = 0.5;
    private const float ObserverSnapDistance = 96f;
    private double observerElapsed = ObserverHeartbeat;
    private Vector2 lastObserverPosition;
    private Vector2 lastObserverVelocity;
    private Vector2 interpolationStart;
    private Vector2 interpolationTarget;
    private double interpolationRemaining;

    private PlayerMoveInput latestInput;
    private readonly Dictionary<int, PlayerMoveInput> clientInputHistory = new();
    private readonly Dictionary<int, MovementSnapshot> clientPredictedHistory = new();

    private PlayerCharacter character;
    private PlayerInput playerInput;
    private MoveComponent moveComponent;

    private int localTick;
    private const double InputTimeoutSeconds = 0.15;
    private double inputAge;
    private int serverTick;

#if TOOLS
    public int ObserverSends { get; private set; }
#endif
    public int ReconciliationCount { get; private set; }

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
        var input = CreateLocalInput(++localTick);

        clientInputHistory[input.Tick] = input;
        moveComponent.ProcessMovement(delta, input);
        clientPredictedHistory[input.Tick] = moveComponent.CreateSnapshot(input.Tick);

        PruneClientHistory();
        RpcId(ServerPeerId, MethodName.SubmitMoveInput, input.Tick, input.Direction);
    }

    private void ProcessServerMovement(double delta)
    {
        serverTick++;
        inputAge += delta;
        var direction = IsLocalOwner() ? CreateLocalInput(serverTick).Direction
            : inputAge <= InputTimeoutSeconds ? latestInput.Direction : Vector2.Zero;
        moveComponent.ProcessMovement(delta, direction);

        if (!IsLocalOwner() && !character.IsQueuedForDeletion() && serverTick % Mathf.Max(1, snapshotIntervalTicks) == 0)
            SendServerSnapshot(moveComponent.CreateSnapshot(latestInput.Tick));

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

    private PlayerMoveInput CreateLocalInput(int tick)
    {
        var direction = new Vector2(playerInput.XDirection, playerInput.YDirection);
        return new PlayerMoveInput(tick, direction.LimitLength());
    }

    private void SendServerSnapshot(MovementSnapshot snapshot)
    {
        RpcId(
            character.PlayerId,
            MethodName.ReceiveServerSnapshot,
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

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
    private void SubmitMoveInput(int tick, Vector2 direction)
    {
        if (!Multiplayer.IsServer())
        {
            return;
        }

        var senderId = Multiplayer.GetRemoteSenderId();
        if (senderId != 0 && (senderId != character.PlayerId || !SceneManager.Instance.Network.Permit(senderId, "move", 180)))
        {
            return;
        }

        if (tick <= latestInput.Tick || !direction.IsFinite())
        {
            return;
        }

        inputAge = 0;
        latestInput = new PlayerMoveInput(tick, direction.LimitLength());
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
    private void ReceiveServerSnapshot(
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

        HandleServerSnapshot(snapshot);
    }

    private void HandleServerSnapshot(MovementSnapshot snapshot)
    {
        if (!clientPredictedHistory.TryGetValue(snapshot.Tick, out var predictedSnapshot)
            || NeedsReconciliation(snapshot, predictedSnapshot))
        {
            ReconciliationCount++;
            var replayedSnapshots = moveComponent.ReconcileFromSnapshot(
                snapshot, GetReplayInputsAfter(snapshot.Tick), GetPhysicsProcessDeltaTime());

            clientPredictedHistory[snapshot.Tick] = snapshot;
            foreach (var replayedSnapshot in replayedSnapshots)
            {
                clientPredictedHistory[replayedSnapshot.Tick] = replayedSnapshot;
            }
        }

        PruneAcknowledgedClientTicks(snapshot.Tick);
    }

    private List<PlayerMoveInput> GetReplayInputsAfter(int tick)
    {
        return clientInputHistory
            .Where(kvp => kvp.Key > tick)
            .OrderBy(kvp => kvp.Key)
            .Select(kvp => kvp.Value)
            .ToList();
    }

    private bool NeedsReconciliation(MovementSnapshot serverSnapshot, MovementSnapshot predictedSnapshot)
    {
        if (serverSnapshot.Position.DistanceTo(predictedSnapshot.Position) > positionCorrectionThreshold)
        {
            return true;
        }

        if (serverSnapshot.Velocity.DistanceTo(predictedSnapshot.Velocity) > velocityCorrectionThreshold)
        {
            return true;
        }

        return serverSnapshot.Stun != predictedSnapshot.Stun
               || Mathf.Abs(serverSnapshot.StunTime - predictedSnapshot.StunTime) > stunTimeCorrectionThreshold
               || serverSnapshot.Hitstun != predictedSnapshot.Hitstun
               || serverSnapshot.Rooted != predictedSnapshot.Rooted
               || serverSnapshot.MovementDisabled != predictedSnapshot.MovementDisabled
               || serverSnapshot.RepositionBlock != predictedSnapshot.RepositionBlock;
    }

    private void PruneAcknowledgedClientTicks(int acknowledgedTick)
    {
        foreach (var tick in clientInputHistory.Keys.Where(t => t <= acknowledgedTick).ToList())
        {
            clientInputHistory.Remove(tick);
        }

        foreach (var tick in clientPredictedHistory.Keys.Where(t => t < acknowledgedTick).ToList())
        {
            clientPredictedHistory.Remove(tick);
        }
    }

    private void PruneClientHistory()
    {
        while (clientInputHistory.Count > maxStoredClientTicks)
        {
            clientInputHistory.Remove(clientInputHistory.Keys.Min());
        }

        while (clientPredictedHistory.Count > maxStoredClientTicks)
        {
            clientPredictedHistory.Remove(clientPredictedHistory.Keys.Min());
        }
    }

    private bool IsLocalOwner()
    {
        return character.PlayerId == Multiplayer.GetUniqueId();
    }
}
