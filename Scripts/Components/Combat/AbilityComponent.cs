using System;
using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts;

public class NetAbility
{
    public float Charge { get; set; }
    public Vector2 Stacks { get; set; }
    public Vector2 Cooldowns { get; set; }
    public Texture2D Icon { get; private set; }
    
    public int SkillLevel { get; set; }

    public string IconPath
    {
        get => iconPath;
        set
        {
            iconPath = value;
            Icon = IconLoader.Instance.LoadImage(value);
        }
    }
    private string iconPath;
    public string GUID { get; set; }
    
    public int Index { get; set; }

    public static NetAbility CreateFromAbility(Ability ability, int index)
    {
        return new NetAbility()
        {
            GUID = ability.GUID,
            Charge = ability.HeldCharge,
            IconPath = ability.IconPath,
            Index = index,
            Cooldowns = new Vector2((float)ability.CurrentCooldown, (float)ability.BaseRechargeDuration),
            Stacks = new Vector2(ability.CurrentStack, ability.MaxStack),
            SkillLevel = ability.UpdateCounter,
        };
    }

    public Godot.Collections.Dictionary<string, Variant> ToDict()
    {
        return new Godot.Collections.Dictionary<string, Variant>()
        {
            { nameof(IconPath), IconPath },
            { nameof(GUID), GUID },
            { nameof(Index), Index },
            { nameof(SkillLevel), SkillLevel },
            { nameof(Stacks), Stacks },
            { nameof(Cooldowns), Cooldowns },
        };
    }

    public static NetAbility CreateFromDict(Godot.Collections.Dictionary<string, Variant> dict)
    {
        return new NetAbility()
        {
            GUID = (string)dict[nameof(GUID)],
            IconPath = (string)dict[nameof(IconPath)],
            Index = (int)dict[nameof(Index)],
            SkillLevel = (int)dict[nameof(SkillLevel)],
            Stacks = dict[nameof(Stacks)].AsVector2(),
            Cooldowns = dict[nameof(Cooldowns)].AsVector2(),
        };
    }
}

public partial class AbilityComponent : Node2D, IComponent
{
    public const int SlotCount = 4;
    private const double BaseAbilityDelaySeconds = 0.4;
    private double abilityDelayRemaining;
    private float sharedCooldownDuration;
    private double sharedCooldownDisplayEnd;
    private Ability pendingManualCast;
    public IEntityComponent Parent { get; set; }
    public void SetParent(IEntityComponent component)
    {
        Parent = component;
    }

    public RingContainer RingContainer { get; private set; }

    private readonly NetAbility[] slots = new NetAbility[SlotCount];
    private readonly Vector3[] lastSentState = new Vector3[SlotCount];
    private readonly Vector3[] runtimeState = new Vector3[SlotCount];
    internal int LoadoutRevision { get; private set; }
    private double timeSinceRuntimeUpdate;
    public event Action<int, NetAbility> SlotChanged;
    public Dictionary<int, Ability> Abilities = new();
    private bool active = false;
    private bool cooldownsPaused = false;
    private const float NetworkUpdateInterval = 0.1f;
    private float networkUpdateTime = NetworkUpdateInterval;

    public override void _EnterTree()
    {
        Name = "AbilityComponent";
        base._EnterTree();
        RingContainer = new RingContainer
        {
            Name = "RingContainer"
        };
        AddChild(RingContainer);
        Parent.EventBus.CombatEventBus.KilledEventHandler += OnPlayerDeath;

        active = true;
    }

    public override void _ExitTree()
    {
        Parent.EventBus.CombatEventBus.KilledEventHandler -= OnPlayerDeath;
    }

    private void OnPlayerDeath(object sender, KilledEventArgs args)
    {
        if (args.Target != Parent) return;
        
        InterruptAbilities();
        active = false;
    }

    public void NotifyAbilityCasted(Ability ability)
    {
        if (ability == pendingManualCast)
        {
            var reduction = ((PlayerCharacter)Parent).StatBlock.GetStat(StatType.AbilityDelayReduction);
            var overflow = ability.BaseRechargeDuration > 0
                ? Math.Clamp(ability.RawCooldown / Ability.MinimumCooldown, 0, 1) : 1;
            var benefit = GameSettings.GameplayConfigManager.Tune("overflowDelay", 1);
            abilityDelayRemaining = BaseAbilityDelaySeconds * Math.Max(0, 1 - reduction / 100.0) *
                Math.Max(0, 1 - (1 - overflow) * benefit);
            sharedCooldownDuration = (float)abilityDelayRemaining;
            var owner = ((PlayerCharacter)Parent).PlayerId;
            if (owner != Multiplayer.GetUniqueId())
                RpcId(owner, MethodName.StartSharedCooldownDisplay, sharedCooldownDuration);
            pendingManualCast = null;
        }
        Parent.EventBus.CombatEventBus.EmitAbilityCasted(new AbilityEventArgs(ability, Parent));
    }

    internal Vector2 GetSharedCooldown()
    {
        var remaining = Multiplayer.IsServer() ? abilityDelayRemaining
            : Math.Max(0, sharedCooldownDisplayEnd - Time.GetTicksUsec() / 1_000_000.0);
        return new Vector2((float)remaining, sharedCooldownDuration);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void StartSharedCooldownDisplay(float duration)
    {
        sharedCooldownDuration = duration;
        sharedCooldownDisplayEnd = Time.GetTicksUsec() / 1_000_000.0 + duration;
    }

    public void ProcessAbilities(double delta, AbilityKeyState[] keyStates)
    {
        if (keyStates.Length < SlotCount)
        {
            throw new ArgumentOutOfRangeException();
        }

        abilityDelayRemaining = Math.Max(0, abilityDelayRemaining - delta);
        for (var slot = 0; slot < SlotCount; slot++)
        {
            if (!Abilities.TryGetValue(slot, out var ability)) continue;
            if (active)
            {
                ability.ProcessAbility((float)delta);
                HandleManualInput(ability, keyStates[slot], delta);
            }
            
            if (!cooldownsPaused)
            {
                ability.UpdateCooldown(delta);
            }

        }

        timeSinceRuntimeUpdate += delta;
        networkUpdateTime += (float)delta;
        if (networkUpdateTime >= NetworkUpdateInterval && Abilities.Count > 0)
        {
            networkUpdateTime = 0;
            SyncAbilities();
        }
    }

    private void HandleManualInput(Ability ability, AbilityKeyState input, double delta)
    {
        if (input == AbilityKeyState.ABILITY_PRESSED)
        {
            // A charge-on-release ability reserves the cast until it fires or is cancelled.
            if (abilityDelayRemaining > 0 || pendingManualCast?.HasPendingUse == true) return;
            pendingManualCast = ability;
        }

        ability.HandleInput(input, delta);
        if (pendingManualCast == ability && !ability.HasPendingUse) pendingManualCast = null;
    }

    public void InterruptAbilities()
    {
        pendingManualCast = null;
        foreach (var ability in Abilities.Values)
        {
            ability.CancelAbility();
        }
    }

    public void RoundReset()
    {
        foreach (var ability in Abilities.Values)
        {
            ability.RoundReset();
        }

        EnterCardDrawPhase();
    }

    public void EnterCardDrawPhase()
    {
        InterruptAbilities();
        abilityDelayRemaining = 0;
        active = false;
        cooldownsPaused = true;
        foreach (var ability in Abilities.Values)
        {
            ability.PrepareForCardDraw();
        }

        SyncAbilities();
    }

    public bool CanReceiveAbility(string guid)
    {
        return CanReceiveAbility(guid, out _);
    }

    private bool CanReceiveAbility(string guid, out Ability existing)
    {
        existing = Abilities.Values.FirstOrDefault(a => a.GUID == guid);
        return existing?.CanUpgrade ?? (Abilities.Count < SlotCount);
    }

    public bool AddUpdateAbility(string abilityGuid)
    {
        if (!CanReceiveAbility(abilityGuid, out var ability)) return false;

        if (ability != null)
        {
            ability.ApplyUpdate();
            if (cooldownsPaused)
            {
                ability.PrepareForCardDraw();
            }
            SyncLoadout();
            return true;
        }

        var newAbility = AbilityManager.Create(abilityGuid, (PlayerCharacter)Parent);
        if (newAbility == null)
        {
            return false;
        }

        if (cooldownsPaused)
        {
            newAbility.PrepareForCardDraw();
        }

        var index = Enumerable.Range(0, SlotCount).First(slot => !Abilities.ContainsKey(slot));
        Abilities.Add(index, newAbility);
        SyncLoadout();
        return true;
    }

    public void Enable()
    {
        active = true;
        cooldownsPaused = false;
        foreach (var ability in Abilities.Values)
        {
            ability.BeginCombat();
        }
    }

    public void Disable()
    {
        InterruptAbilities();
        active = false;
    }

    private void SyncAbilities()
    {
        if (!Multiplayer.IsServer() || Abilities.Count == 0) return;
        var changed = false;
        for (var slot = 0; slot < SlotCount; slot++)
        {
            runtimeState[slot] = Abilities.TryGetValue(slot, out var ability)
                ? new Vector3((float)ability.CurrentCooldown, ability.CurrentStack, ability.HeldCharge) : Vector3.Zero;
            changed |= runtimeState[slot] != lastSentState[slot];
        }

        // Repeat unchanged state occasionally so a lost final charge or cooldown recovers.
        if (!changed && timeSinceRuntimeUpdate < 1) return;
        timeSinceRuntimeUpdate = 0;
        runtimeState.CopyTo(lastSentState, 0);
        var owner = ((PlayerCharacter)Parent).PlayerId;
        if (owner == Multiplayer.GetUniqueId()) UpdateRuntimeState(LoadoutRevision, runtimeState);
        else RpcId(owner, MethodName.UpdateRuntimeState, LoadoutRevision, runtimeState);
    }

    public NetAbility GetNetAbility(int slot) => slots[slot];

    public IList<NetAbility> GetNetAbilities() => slots.Where(ability => ability != null).ToList();

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
    private void UpdateRuntimeState(int revision, Vector3[] state)
    {
        if (LoadoutRevision != revision || state.Length != SlotCount) return;
        for (var i = 0; i < SlotCount; i++)
        {
            var ability = slots[i];
            if (ability == null || (ability.Cooldowns.X == state[i].X && ability.Stacks.X == state[i].Y && ability.Charge == state[i].Z)) continue;
            ability.Charge = state[i].Z;
            ability.Cooldowns = new Vector2(state[i].X, ability.Cooldowns.Y);
            ability.Stacks = new Vector2(state[i].Y, ability.Stacks.Y);
            SlotChanged?.Invoke(i, ability);
        }
    }

    public void Cleanup()
    {
        InterruptAbilities();
        foreach (var ability in Abilities.Values)
        {
            ability.ClearAbility();
        }
    }
    
    public void SwapAbilities(int targetIndex, int sourceIndex)
    {
        RpcId(1, MethodName.swapAbilitiesServer,  targetIndex, sourceIndex);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = true, TransferMode =  MultiplayerPeer.TransferModeEnum.Reliable)]
    private void swapAbilitiesServer(int targetIndex, int sourceIndex)
    {
        var sender = Multiplayer.GetRemoteSenderId();
        if (!SceneManager.Instance.Network.Permit(sender, "swapAbility", 10) || sender != ((PlayerCharacter)Parent).PlayerId
            || targetIndex is < 0 or >= SlotCount || targetIndex == sourceIndex
            || !Abilities.Remove(sourceIndex, out var source)) return;

        if (pendingManualCast == source || pendingManualCast == Abilities.GetValueOrDefault(targetIndex))
        {
            pendingManualCast?.CancelAbility();
            pendingManualCast = null;
        }
        if (Abilities.TryGetValue(targetIndex, out var target))
        {
            Abilities[sourceIndex] = target;
        }
        Abilities[targetIndex] = source;

        SyncLoadout();
    }

    internal void RefreshRewardRecharge(string abilityGuid)
    {
        if (cooldownsPaused)
            foreach (var ability in Abilities.Values)
                if (abilityGuid == null || ability.GUID == abilityGuid) ability.PrepareForCardDraw();
        SyncLoadout();
    }

    private void SyncLoadout()
    {
        var loadout = new Godot.Collections.Array<Godot.Collections.Dictionary<string, Variant>>();
        foreach (var (slot, ability) in Abilities)
            loadout.Add(NetAbility.CreateFromAbility(ability, slot).ToDict());

        Rpc(MethodName.ReceiveLoadout, LoadoutRevision + 1, loadout);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveLoadout(int revision, Godot.Collections.Array<Godot.Collections.Dictionary<string, Variant>> loadout)
    {
        LoadoutRevision = revision;
        Array.Clear(slots);
        foreach (var entry in loadout)
        {
            var ability = NetAbility.CreateFromDict(entry);
            slots[ability.Index] = ability;
        }
        for (var i = 0; i < SlotCount; i++) SlotChanged?.Invoke(i, slots[i]);
    }
}
