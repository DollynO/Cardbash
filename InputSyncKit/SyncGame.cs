using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CardBase.InputSync;

public partial class SyncGame : Node2D
{
    [Export] public PackedScene PlayerView { get; set; }
    private InputService service;
    private OptionButton selector;
    private LineEdit address;
    private Label stats;
    private Button host, join, leave, move;
    private readonly Dictionary<int,Node2D> views = new();

    public override void _Ready()
    {
        service = GetNode<InputService>("InputService");
        service.Sample = Sample;
        var bar = GetNode<HBoxContainer>("HUD/Panel/Bar");
        address = bar.GetNode<LineEdit>("Address");
        selector = bar.GetNode<OptionButton>("Transport");
        foreach (var name in Enum.GetNames<Profile>()) selector.AddItem(name);
        selector.Selected = (int)service.Delivery;
        selector.ItemSelected += index => service.Delivery = (Profile)index;
        host = bar.GetNode<Button>("Host");
        join = bar.GetNode<Button>("Join");
        leave = bar.GetNode<Button>("Leave");
        move = bar.GetNode<Button>("Move");
        host.Pressed += service.Host;
        join.Pressed += () => service.Join(address.Text);
        leave.Pressed += service.Stop;
        move.Pressed += MoveGuests;
        stats = GetNode<Label>("HUD/Panel/Stats");
    }

    private Controls Sample()
    {
        if (address.HasFocus()) return default;
        var axis = Input.GetVector("MoveLeft", "MoveRight", "MoveUp", "MoveDown");
        if (axis == Vector2.Zero) axis = Input.GetVector("ui_left", "ui_right", "ui_up", "ui_down");
        return Controls.Sample(axis.X, axis.Y, Input.IsKeyPressed(Key.Shift));
    }

    private void MoveGuests()
    {
        foreach (var (id, state) in service.States.ToArray())
            if (id != 1) service.SetAuthoritativeState(id, state with { X = state.X + (state.X < 480 * 127 ? 152 : -152) * 127 });
    }

    private static Vector2 PositionOf(Motor state) => new(state.X / 127f, state.Y / 127f);

    public override void _Process(double delta)
    {
        var size = GetViewportRect().Size;
        float scale = Mathf.Min(size.X / 960, size.Y / 540);
        Scale = Vector2.One * scale;
        Position = (size - new Vector2(960, 540) * scale) / 2;
        GetNode<CanvasLayer>("HUD").Transform = Transform;
        host.Disabled = join.Disabled = selector.Disabled = service.Active;
        address.Editable = leave.Disabled = !service.Active;
        move.Disabled = !service.Hosting;
        stats.Text = $"{service.Status}  {service.Negotiated}   Peers {service.States.Count}   Tick {service.HostTick}   ACK {service.Ack}   Pending {service.Pending}   Corrections {service.Corrections}";
        foreach (var id in views.Keys.Except(service.States.Keys).ToArray())
        {
            views[id].QueueFree();
            views.Remove(id);
        }
        foreach (var (id, state) in service.States)
        {
            var target = PositionOf(state);
            bool local = id == service.LocalId;
            if (!views.TryGetValue(id, out var view))
            {
                views[id] = view = PlayerView.Instantiate<Node2D>();
                view.Name = $"Peer{id}";
                view.Modulate = local ? Colors.SpringGreen : Colors.DeepSkyBlue;
                view.Position = target;
                GetNode("Players").AddChild(view);
            }
            view.Position = local || view.Position.DistanceTo(target) > 96
                ? target : view.Position.Lerp(target, 1 - Mathf.Exp(-20 * (float)delta));
        }
        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(0, 0, 960, 540), new Color("111929"));
        DrawRect(new Rect2(0, 96, 960, 444), new Color("1c3041"));
        for (int i = 40; i < 960; i += 40) DrawLine(new(i, 96), new(i, 540), new Color("243b50"));
        for (int i = 136; i < 540; i += 40) DrawLine(new(0, i), new(960, i), new Color("243b50"));
        if (service.States.ContainsKey(service.LocalId))
            DrawArc(PositionOf(service.Authority), 19, 0, Mathf.Tau, 48, Colors.Orange, 2, true);
    }
}
