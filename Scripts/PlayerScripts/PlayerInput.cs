using System.Collections.Generic;
using CardBase.Scripts;
using Godot;

namespace CardBase.Scripts.PlayerScripts;

public enum AbilityNumber
{
    ABILITY_0 = 0,
    ABILITY_1 = 1,
    ABILITY_2 = 2,
    ABILITY_3 = 3,
}

public enum AbilityKeyState
{
    ABILITY_NONE = 0,
    ABILITY_PRESSED = 1,
    ABILITY_HOLD = 2,
    ABILITY_RELEASED = 3,
}

public partial class PlayerInput : MultiplayerSynchronizer
{

    
    [Export]
    public float XDirection;

    [Export]
    public float YDirection;

    private readonly Queue<AbilityKeyState>[] pendingAbilityStates =
    {
        new Queue<AbilityKeyState>(),
        new Queue<AbilityKeyState>(),
        new Queue<AbilityKeyState>(),
        new Queue<AbilityKeyState>()
    };
    private readonly bool[] heldAbilities = new bool[AbilityComponent.SlotCount];
    private bool gameplayInputBlockedLastFrame;
#if TOOLS
    internal int AcceptedPresses { get; private set; }
#endif

    [Export]
    public Node2D LookAtRotation;

    [Export] public float LookAtRotationValue;

    [Export] public Vector2 ClientGlobalMousePosition;

    public override void _Ready()
    {

        if (GetMultiplayerAuthority() != Multiplayer.GetUniqueId())
        {
            SetPhysicsProcess(false);
            SetProcessInput(false);
        }
        else AbilityKeyBindings.ApplySavedBindings();
    }

    // Called every frame. 'delta' is the elapsed time since the previous frame.
    public override void _PhysicsProcess(double delta)
    {
        if (DebugConsoleWindow.BlocksGameplayInput)
        {
            if (!gameplayInputBlockedLastFrame)
            {
                ReleaseHeldAbilityInputs();
            }

            gameplayInputBlockedLastFrame = true;
            XDirection = 0f;
            YDirection = 0f;
            return;
        }

        gameplayInputBlockedLastFrame = false;
        XDirection = Input.GetAxis("MoveLeft", "MoveRight");
        YDirection = Input.GetAxis("MoveUp", "MoveDown");
        ClientGlobalMousePosition = GetParent<PlayerCharacter>().GetGlobalMousePosition();
#if TOOLS
        if (CardBase.Playtesting.PlaytestBridge.TryGetAimPosition(out var playtestAim))
        {
            ClientGlobalMousePosition = playtestAim;
        }
#endif
        var desiredRotation = (ClientGlobalMousePosition - LookAtRotation.GlobalPosition).Angle() - Mathf.Tau / 4;
        LookAtRotation.Rotation = Mathf.LerpAngle(
            LookAtRotation.Rotation,
            desiredRotation,
            GetAimRotationSpeed());
        LookAtRotationValue = LookAtRotation.Rotation;
    }

    private float GetAimRotationSpeed()
    {
        var player = GetParent<PlayerCharacter>();
        if (player?.StatBlock == null || !player.StatBlock.ReplicatedCurrent.ContainsKey((int)StatType.AimRotationSpeed))
        {
            return 1f;
        }

        return Mathf.Clamp(player.StatBlock.GetStat(StatType.AimRotationSpeed), 0f, 1f);
    }

    public override void _Input(InputEvent @event)
    {
        if (GetMultiplayerAuthority() != Multiplayer.GetUniqueId())
        {
            return;
        }

        if (DebugConsoleWindow.BlocksGameplayInput)
        {
            return;
        }

        if (@event is InputEventKey { Echo: true } or InputEventKey {CtrlPressed: true})
        {
            return;
        }

        for (var i = 0; i < AbilityKeyBindings.AbilityActions.Length; i++)
        {
            if (@event.IsActionPressed(AbilityKeyBindings.AbilityActions[i]))
            {
                SendAbilityPressed(i);
            }

            if (@event.IsActionReleased(AbilityKeyBindings.AbilityActions[i]))
            {
                SendAbilityReleased(i);
            }
        }
    }

    public AbilityKeyState[] ConsumeAbilityKeyStates()
    {
        var states = new AbilityKeyState[AbilityComponent.SlotCount];
        for (var i = 0; i < AbilityComponent.SlotCount; i++)
        {
            if (pendingAbilityStates[i].Count > 0)
            {
                states[i] = pendingAbilityStates[i].Dequeue();
            }
            else if (heldAbilities[i])
            {
                states[i] = AbilityKeyState.ABILITY_HOLD;
            }
            else
            {
                states[i] = AbilityKeyState.ABILITY_NONE;
            }
        }

        return states;
    }

    private void SendAbilityPressed(int slot)
    {
        if (Multiplayer.IsServer())
        {
            RequestAbilityPressed(slot);
            return;
        }

        RpcId(1, MethodName.RequestAbilityPressed, slot);
    }

    private void SendAbilityReleased(int slot)
    {
        if (Multiplayer.IsServer())
        {
            RequestAbilityReleased(slot);
            return;
        }

        RpcId(1, MethodName.RequestAbilityReleased, slot);
    }

    private void ReleaseHeldAbilityInputs()
    {
        if (GetMultiplayerAuthority() != Multiplayer.GetUniqueId())
        {
            return;
        }

        for (var i = 0; i < AbilityComponent.SlotCount; i++)
        {
            SendAbilityReleased(i);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestAbilityPressed(int slot)
    {
        if (!IsValidAbilityRequest(slot))
        {
            return;
        }

#if TOOLS
        AcceptedPresses++;
#endif
        pendingAbilityStates[slot].Enqueue(AbilityKeyState.ABILITY_PRESSED);
        heldAbilities[slot] = true;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestAbilityReleased(int slot)
    {
        if (!IsValidAbilityRequest(slot))
        {
            return;
        }

        pendingAbilityStates[slot].Enqueue(AbilityKeyState.ABILITY_RELEASED);
        heldAbilities[slot] = false;
    }

    private bool IsValidAbilityRequest(int slot)
    {
        if (!Multiplayer.IsServer() || slot is < 0 or >= AbilityComponent.SlotCount)
        {
            return false;
        }

        var senderId = Multiplayer.GetRemoteSenderId();
        if (senderId == 0) return GetMultiplayerAuthority() == 1;
        return senderId == GetMultiplayerAuthority() && SceneManager.Instance.Network.Permit(senderId, "abilityInput", 90);
    }
}
