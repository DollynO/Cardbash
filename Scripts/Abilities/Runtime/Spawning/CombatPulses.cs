using System.Collections.Generic;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

public partial class GlobalAbilitySpawner
{
    // Instant contacts have no persistent collision body. Only their rings travel over the network.
    private readonly HashSet<Vector3> outgoingRings = new();
    private readonly Dictionary<Vector3, double> rings = new();
    private readonly List<Vector3> expired = new();
    private double visualTime;

    internal void Pulse(PlayerCharacter owner, Vector2 center, float radius, bool fire,
        System.Action<PlayerCharacter> onHit)
    {
        radius *= owner.ItemManagerComponent.Reach;
        using var shape = new CircleShape2D { Radius = radius };
        using var query = new PhysicsShapeQueryParameters2D
        {
            Shape = shape,
            Transform = new Transform2D(0, center),
            CollisionMask = CombatCollisionLayers.Player
        };
        var contacts = GetWorld2D().DirectSpaceState.IntersectShape(query, 128);
        foreach (var contact in contacts)
            if (contact["collider"].AsGodotObject() is PlayerCharacter target && target != owner)
                onHit(target);
        outgoingRings.Add(new Vector3(center.X, center.Y, fire ? radius : -radius));
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
    private void ShowRings(Vector3[] batch)
    {
        if (GameManager?.Phase != MatchPhase.Combat || DisplayServer.GetName() == "headless") return;
        foreach (var ring in batch) rings[ring] = visualTime + .18;
    }

    public override void _Process(double delta)
    {
        if (outgoingRings.Count > 0)
        {
            Rpc(MethodName.ShowRings, System.Linq.Enumerable.ToArray(outgoingRings));
            outgoingRings.Clear();
        }
        if (rings.Count == 0) return;
        visualTime += delta;
        foreach (var (ring, until) in rings)
            if (until <= visualTime) expired.Add(ring);
        foreach (var key in expired) rings.Remove(key);
        expired.Clear();
        QueueRedraw();
    }

    public override void _Draw()
    {
        foreach (var (ring, until) in rings)
        {
            var color = ring.Z > 0 ? Colors.OrangeRed : Colors.Crimson;
            var center = ToLocal(new Vector2(ring.X, ring.Y));
            float alpha = (float)((until - visualTime) / .18);
            DrawCircle(center, Mathf.Abs(ring.Z), new Color(color, .14f * alpha));
            DrawArc(center, Mathf.Abs(ring.Z), 0, Mathf.Tau, 48, new Color(color, .85f * alpha), 3);
        }
    }
}
