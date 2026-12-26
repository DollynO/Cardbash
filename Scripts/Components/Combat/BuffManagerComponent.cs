using System;
using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.Abilities.Buffs;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts;

public partial class BuffManagerComponent : Node2D, IComponent
{
    public IEntityComponent Parent { get; set; }
    public void SetParent(IEntityComponent component)
    {
        this.Parent = component;
    }
    private List<Buff> activeBuffs = new();
    private Dictionary<Buff, BuffIconTemplate> buffIcons = new();
    private BuffRow2D buffRow;
    private MultiplayerSpawner spawner;

    public override void _EnterTree()
    {
        base._EnterTree();
        Name = "BuffManagerComponent";
    }

    public override void _Ready()
    {
        Position = new Vector2(0, 0);
        if (!Multiplayer.IsServer())
        {
            SetProcess(false);
        }

        buffRow = new BuffRow2D();
        buffRow.Name = "buffRow";
        buffRow.SetMultiplayerAuthority(1);
        AddChild(buffRow);
        buffRow.Position = new Vector2(0, -40);

        spawner = new MultiplayerSpawner();
        AddChild(spawner);
        spawner.Name = "BuffIconSpawner";
        spawner.SetMultiplayerAuthority(1);
        spawner.SpawnPath = spawner.GetPathTo(buffRow);
        spawner.SpawnFunction = new Callable(this, MethodName.CustomSpawner);
        spawner.Spawned += OnIconSpawned;
    }

    public override void _Process(double delta)
    {
        var tmpActiveBuffs = new List<Buff>(activeBuffs);
        foreach (var buff in tmpActiveBuffs)
        {
            if (buff.OnTick((float)delta))
            {

                RemoveBuff(buff);
                activeBuffs.Remove(buff);
            }
            else
            {
                if (buffIcons.ContainsKey(buff))
                {
                    buffIcons[buff].UpdateTimer(buff.RemainingDuration, buff.Duration);
                    buffIcons[buff].UpdateStacks(buff.StackCount);
                }
            }
        }
    }

    private void RemoveBuff(Buff buff)
    {
        buff.OnDeactivate();
        if (buffIcons.ContainsKey(buff))
        {
            buffRow.RemoveBuffIcon(buffIcons[buff]);
            buffIcons.Remove(buff);
        }
    }

    public void ApplyBuff(Buff buff)
    {
        if (Parent is PlayerCharacter guarded && guarded.ItemManagerComponent.Effect("Antitoxin") > 0 && buff.Caller != guarded) return;
        if (Parent is PlayerCharacter player && !player.IsTargetable)
        {
            return;
        }

        var existing = activeBuffs
            .FirstOrDefault(b => b.GetType() == buff.GetType() && b.Caller == buff.Caller);

        if (existing == null)
        {
            buff.Target ??= Parent;
            activeBuffs.Add(buff);
            var dict = new Godot.Collections.Dictionary<string, Variant>
            {
                ["texture"] = buff.IconPath,
                ["buffId"] = buff.Guid,
                ["buffType"] = (int)buff.BuffType,
                ["statusAnnotation"] = buff.StatusAnnotation,
                ["syncGuid"] = Guid.NewGuid().ToString("N")
            };
            var node = spawner.Spawn(dict);
            buffIcons.Add(buff, (BuffIconTemplate)node);
            buffRow.AddBuffIcon((BuffIconTemplate)node);
            buff.OnActivate();
        }
        else
        {
            if (existing is BlessedGuard guard && buff is BlessedGuard application)
                guard.RefreshFrom(application);
            if (existing is BaseDoTBuff activeDot && buff is BaseDoTBuff addedDot) activeDot.RecordReapplication(addedDot);
            existing.OnActivate();
        }
    }

    internal int GetComboStackCount(ComboBuff match)
    {
        var count = 0;
        if (Multiplayer.IsServer())
        {
            foreach (var buff in activeBuffs)
                if (buff.RemainingDuration > 0 && match.Matches(buff.Guid, buff.BuffType))
                    count += buff.StackCount;
            return count;
        }

        if (buffRow == null) return 0;
        for (var i = 0; i < buffRow.GetChildCount(); i++)
            if (buffRow.GetChild(i) is BuffIconTemplate icon && !icon.IsQueuedForDeletion()
                && icon.RemainingDurationPercentage > 0 && match.Matches(icon.BuffId, icon.BuffType))
                count += icon.CurrentStack;
        return count;
    }

    internal int ConsumeComboStacks(ComboBuff match)
    {
        var count = 0;
        for (var i = activeBuffs.Count - 1; i >= 0; i--)
        {
            var buff = activeBuffs[i];
            if (buff.RemainingDuration <= 0 || !match.Matches(buff.Guid, buff.BuffType)) continue;
            count += buff.StackCount;
            activeBuffs.RemoveAt(i);
            RemoveBuff(buff);
        }
        return count;
    }

    public int ConsumeBuff(Type consumeType)
    {
        if (!consumeType.IsSubclassOf(typeof(Buff)))
        {
            throw new ArgumentException("wrong consume type");
        }

        var buffCounts = this.activeBuffs.Where(b => b.GetType() == consumeType).ToList();
        var count = 0;
        foreach (var buff in buffCounts)
        {
            count += buff.StackCount;
            buff.RemainingDuration = 0;
        }

        return count;
    }

    public int ConsumeBuffType(DamageType type)
    {
        var buffCounts = this.activeBuffs.Where(b => b.BuffType == type).ToList();
        var count = buffCounts.Sum(buff => buff.StackCount);
        foreach (var buff in buffCounts)
        {
            buff.RemainingDuration = 0;
        }

        return count;
    }

    public int CountBuff(Type consumeType)
    {
        if (!consumeType.IsSubclassOf(typeof(Buff)))
        {
            throw new ArgumentException("wrong consume type");
        }

        var buffs = this.activeBuffs.Where(b => b.GetType() == consumeType).ToList();
        var count = buffs.Sum(buff => buff.StackCount);
        return count;
    }

    public List<T> GetActiveBuffs<T>() where T : class
    {
        return activeBuffs.OfType<T>().ToList();
    }

    private Node CustomSpawner(Variant data)
    {
        var dic = data.AsGodotDictionary<string, Variant>();
        var node = new BuffIconTemplate
        {
            BuffId = (string)dic["buffId"],
            BuffType = (DamageType)(int)dic["buffType"],
            StatusAnnotation = (string)dic["statusAnnotation"]
        };
        node.SetBuff(IconLoader.Instance.LoadImage((string)dic["texture"]));
        node.Name = (string)dic["syncGuid"];
        node.SetMultiplayerAuthority(1);
        return node;
    }

    private void OnIconSpawned(Node node)
    {
        buffRow.AddBuffIcon((BuffIconTemplate)node);
    }

    public void ClearAllBuffs()
    {
        if (!Multiplayer.IsServer())
            return;

        SetProcess(false);

        foreach (var activeBuff in activeBuffs)
        {
            RemoveBuff(activeBuff);
        }

        activeBuffs.Clear();

        SetProcess(true);
    }
}
