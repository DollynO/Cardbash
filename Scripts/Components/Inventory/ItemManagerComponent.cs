using System;
using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts.Items;
using CardBase.Scripts.GameSettings;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts;

public partial class ItemManagerComponent : Node2D, IComponent
{
    public IEntityComponent Parent { get; set; }

    public readonly List<Item> Items = new();
    public readonly Dictionary<string, NetItem> NetItems = new();

    public event EventHandler<ItemEventArgs> ItemAdded;
    public event EventHandler<ItemEventArgs> ItemRemoved;
    public event EventHandler<ItemEventArgs> ItemEnabled;
    public event EventHandler<ItemEventArgs> ItemDisabled;

    internal int EchoCopies { get; private set; }
    // X is the stored spark count, Y is the capacity from enabled copies.
    internal Vector2I StormSparks { get; private set; }
    internal event Action StormSparksChanged;
    private int quiverCopies;
    private float chargeDistance;
    private float sparkDistance = 250f;
    private int projectileCasts;

    internal void RefreshCombatItems()
    {
        EchoCopies = ActiveCopies(ItemIds.EchoHammer);
        var capacity = ActiveCopies(ItemIds.StormSpool);
        quiverCopies = ActiveCopies(ItemIds.CrookedQuiver);
        sparkDistance = Math.Max(1f, GameplayConfigManager.GetItemParam(ItemIds.StormSpool, "sparkDistance", 250f));
        if (StormSparks.X >= capacity) chargeDistance = 0;
        SetStormSparks(Math.Min(StormSparks.X, capacity), capacity);
        if (quiverCopies == 0) projectileCasts = 0;
    }

    private int ActiveCopies(string guid) => Items.Count(item => item.GUID == guid && !item.IsDisabled);

    internal void ResetCombatItems()
    {
        ClearChaos();
        chargeDistance = 0;
        SetStormSparks(0, StormSparks.Y);
        projectileCasts = 0;
    }

    private float rewardSteal;
    internal float Lifesteal => Count(Chaos.ImmortalFlesh) > 0 ? 0 : rewardSteal + Bonus(Chaos.Bloodlust);
    private float stationaryRate;

    internal void RefreshHealingItems()
    {
        rewardSteal = 0;
        stationaryRate = 0;
        foreach (var item in Items.OfType<RewardItem>().Where(item => !item.IsDisabled))
        {
            if (item.Card.Effect == Cards.RewardEffect.Lifesteal) rewardSteal += RewardItem.Balance.Lifesteal;
            stationaryRate += item.StationaryRate;
        }
    }

    private Vector2? healingPosition;
    private double stationaryTime;

    public override void _PhysicsProcess(double delta)
    {
        if (Multiplayer.IsServer() && Parent is PlayerCharacter) TickChaos(delta);
        if (stationaryRate <= 0) return;
        if (!Multiplayer.IsServer() || Parent is not PlayerCharacter player ||
            player.Match?.Phase != MatchPhase.Combat || !player.IsTargetable ||
            healingPosition != player.GlobalPosition)
        {
            healingPosition = (Parent as PlayerCharacter)?.GlobalPosition;
            stationaryTime = 0;
            return;
        }
        stationaryTime += delta;
        var activeTime = Math.Clamp(stationaryTime - 1, 0, delta);
        if (activeTime <= 0 || player.HealthComponent.CurrentHealth >= player.HealthComponent.MaxHealth) return;
        player.HealthComponent.ApplyHeal((float)activeTime * stationaryRate);
    }

    internal void RecordTravel(float distance)
    {
        if (StormSparks.X >= StormSparks.Y) return;
        chargeDistance += distance;
        var gained = (int)(chargeDistance / sparkDistance);
        if (gained == 0) return;
        var stored = Math.Min(StormSparks.X + gained, StormSparks.Y);
        chargeDistance = stored == StormSparks.Y ? 0f : chargeDistance % sparkDistance;
        SetStormSparks(stored, StormSparks.Y);
    }

    private void SetStormSparks(int stored, int capacity)
    {
        var next = new Vector2I(stored, capacity);
        if (next != StormSparks) Rpc(MethodName.SyncStormSparks, next);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SyncStormSparks(Vector2I value)
    {
        StormSparks = value;
        StormSparksChanged?.Invoke();
    }

    internal void DischargeStormSpool(HitContext context)
    {
        var sparks = StormSparks.X;
        if (sparks == 0) return;
        SetStormSparks(0, StormSparks.Y);
        if (!context.Damages.TryGetValue(DamageType.Lightning, out var lightning))
        {
            lightning = new Damage { Type = DamageType.Lightning };
            context.Damages.Add(DamageType.Lightning, lightning);
        }
        lightning.DamageNumber += sparks * GameplayConfigManager.GetItemParam(ItemIds.StormSpool, "sparkDamage", 5f);
    }

    internal void OnProjectileCast(Ability ability, ProjectileSpawnRequest primary, Vector2 position,
        Vector2 direction, float lifetime)
    {
        if (quiverCopies == 0 || ++projectileCasts < 3) return;
        projectileCasts = 0;
        var player = (PlayerCharacter)Parent;
        var baseDamage = ability switch
        {
            CorruptedBolt => Abilities.Buffs.DoTs.Corruption.TotalDamage,
            Agony => Abilities.Buffs.DoTs.Agony.TotalDamage * (ability.UpdateCounter >= 1 ? 4 : 1),
            _ => (float)ability.BaseDamage,
        };
        var damage = baseDamage * GameplayConfigManager.GetItemParam(ItemIds.CrookedQuiver, "damageFraction", .2f);
        var spread = GameplayConfigManager.GetItemParam(ItemIds.CrookedQuiver, "spreadDegrees", 12f);
        var spacing = Mathf.Tan(Mathf.DegToRad(Mathf.Clamp(spread, 0f, 89f)));
        for (var pair = 1; pair <= quiverCopies; pair++)
        {
            var angle = Mathf.Atan(spacing * pair);
            FireSideShot(-angle);
            FireSideShot(angle);
        }

        void FireSideShot(float angle)
        {
            var request = new ProjectileSpawnRequest
            {
                Caller = player,
                StartPosition = position,
                Visual = new ProjectileVisualConfig { AnimationPath = primary.Visual.AnimationPath,
                    AnimationOffset = primary.Visual.AnimationOffset, Scale = primary.Visual.Scale * .65f },
                Movement = new ProjectileMovementConfig { Speed = primary.Movement.Speed,
                    Direction = direction.Rotated(angle).Normalized(), BounceCount = primary.Movement.BounceCount },
                Collision = new ProjectileCollisionConfig { CollisionMask = CombatCollisionLayers.TargetableEntities },
                Health = new ProjectileHealthConfig { Life = 0 },
                Lifetime = new ProjectileLifetimeConfig { Seconds = lifetime },
            };
            var bolt = player.Match.AbilitySpawner.SpawnProjectile(request, new ProjectileRuntime
            {
                OnHit = (target, shot) => CombatItem.DealItemHit(ability, "Crooked Quiver", target, shot, damage),
            });
            // All shots leave the same muzzle. The bonus bolts pass through other projectiles.
            if (bolt != null)
            {
                bolt.CastEffects = player.Match.AbilitySpawner.CurrentCastEffects;
                bolt.CollisionLayer = 0;
            }
        }
    }

    internal double GetRewardRechargeMultiplier(string guid)
    {
        var multiplier = 1d;
        foreach (var item in Items)
            if (item is RewardItem reward) multiplier *= reward.GetRechargeMultiplier(guid);
        return multiplier;
    }

    internal void NotifyRewardHit(PlayerCharacter attacker, AbilityVolume volume, HitContext hit, float damage)
    {
        foreach (var item in Items)
            if (item is RewardItem reward)
                reward.OnAbilityHit(attacker, volume.CastEffects ??= new AbilityCastEffects(), hit, damage);
    }

    internal int GetRewardDrawWeight(string guid)
    {
        var weight = 0;
        foreach (var item in Items)
            if (item is RewardItem reward) weight += reward.GetDrawWeight(guid);
        return weight;
    }

    public void AddNewItem(Item item)
    {
        Items.Add(item);
        item.ApplyItem(Parent);
        Rpc(MethodName.addNetItem, item.InstanceGuid, new NetItem(item).ToDict());
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void addNetItem(string guid, Godot.Collections.Dictionary<string, Variant> dict)
    {
        NetItems.Add(guid, NetItem.FromDict(dict));
        RefreshChaos();
        ItemAdded?.Invoke(this, new ItemEventArgs { InstanceGuid = guid });
    }

    public void RemoveItem(Item item)
    {
        Items.Remove(item);
        item.RemoveItem(Parent);
        Rpc(MethodName.removeNetItem, item.InstanceGuid);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void removeNetItem(string guid)
    {
        NetItems.Remove(guid);
        RefreshChaos();
        ItemRemoved?.Invoke(this, new ItemEventArgs { InstanceGuid = guid });
    }

    public void TemporaryDisableItem(string itemInstanceGuid)
    {
        var item = Items.FirstOrDefault(i => i.InstanceGuid == itemInstanceGuid && !i.IsDisabled);
        item?.DisableItem(Parent);
        Rpc(MethodName.disableItem, itemInstanceGuid);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void disableItem(string itemInstanceGuid)
    {
        var netItem = NetItems.FirstOrDefault(kvp => kvp.Key == itemInstanceGuid).Value;
        if (netItem != null)
        {
            netItem.IsDisabled = true;
            RefreshChaos();
            ItemDisabled?.Invoke(this, new ItemEventArgs { InstanceGuid = itemInstanceGuid });
        }
    }

    public void TemporaryEnableItem(string itemInstanceGuid)
    {
        var item = Items.FirstOrDefault(i => i.InstanceGuid == itemInstanceGuid && i.IsDisabled);
        item?.EnableItem(Parent);
        Rpc(MethodName.enableItem, itemInstanceGuid);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void enableItem(string itemInstanceGuid)
    {
        var netItem = NetItems.FirstOrDefault(kvp => kvp.Key == itemInstanceGuid).Value;
        if (netItem != null)
        {
            netItem.IsDisabled = false;
            RefreshChaos();
            ItemEnabled?.Invoke(this, new ItemEventArgs { InstanceGuid = itemInstanceGuid });
        }
    }
}

public class ItemEventArgs : EventArgs
{
    public string InstanceGuid { get; set; }
}