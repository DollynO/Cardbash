using System.Collections.Generic;
using CardBase.Scripts.GameSettings;
using Godot;

namespace CardBase.Scripts;

internal partial class TeammateIndicators(GameManager match, Control playerBar) : Node2D
{
    private const float EdgeInset = 32f;
    private const float ArrowSpacing = 42f;
    private static readonly Vector2[] Arrow = [new(17, 0), new(-12, -12), new(-6, 0), new(-12, 12)];
    private static readonly Vector2[] Outline = [.. Arrow, Arrow[0]];
    private static readonly Color OutlineColor = new("171820");

    internal readonly record struct Marker(long PlayerId, Vector2 Position, Vector2 Direction);
    private readonly List<Marker> markers = new();
    internal IReadOnlyList<Marker> Markers => markers;
    private Color teamColor;

    public override void _Process(double delta)
    {
        var hadMarkers = markers.Count > 0;
        markers.Clear();

        var local = match.GetPlayerCharacter(Multiplayer.GetUniqueId());
        if (match.Phase == MatchPhase.Combat && local != null && local.TeamId >= 0
            && local.GetCameraTarget().TeamId == local.TeamId
            && match.TeamSystem.Teams.TryGetValue(local.TeamId, out var team) && team.Players.Count > 1)
        {
            var view = GetViewport();
            var bounds = view.GetVisibleRect();
            var inset = bounds.Grow(-EdgeInset);
            if (inset.HasArea())
            {
                var canvas = view.GetCanvasTransform();
                var center = inset.GetCenter();
                var half = inset.Size * 0.5f;
                var playerBarBounds = playerBar.GetGlobalRect().Grow(EdgeInset);
                teamColor = ColorPlate.GetColor(local.TeamId);
                foreach (var teammate in team.Players)
                {
                    if (teammate == local || !teammate.IsTargetable) continue;
                    var screenPosition = canvas * teammate.GlobalPosition;
                    if (bounds.HasPoint(screenPosition)) continue;

                    var offset = screenPosition - center;
                    var horizontal = Mathf.Abs(offset.X) / half.X;
                    var vertical = Mathf.Abs(offset.Y) / half.Y;
                    var edge = center + offset / Mathf.Max(horizontal, vertical);
                    edge = SpaceAlongEdge(edge, horizontal >= vertical, inset, playerBarBounds);
                    markers.Add(new Marker(teammate.PlayerId, edge, (screenPosition - edge).Normalized()));
                }
            }
        }

        if (hadMarkers || markers.Count > 0) QueueRedraw();
    }

    private Vector2 SpaceAlongEdge(Vector2 edge, bool side, Rect2 bounds, Rect2 playerBarBounds)
    {
        var axis = side ? Vector2.Down : Vector2.Right;
        var length = side ? bounds.Size.Y : bounds.Size.X;
        for (var distance = 0f; distance <= length; distance += ArrowSpacing)
        {
            var displacement = axis * distance;
            if (IsAvailable(edge + displacement, bounds, playerBarBounds)) return edge + displacement;
            if (distance > 0f && IsAvailable(edge - displacement, bounds, playerBarBounds)) return edge - displacement;
        }
        return edge;
    }

    private bool IsAvailable(Vector2 point, Rect2 bounds, Rect2 playerBarBounds)
    {
        const float roundingMargin = 0.1f;
        var inclusive = bounds.Grow(roundingMargin);
        if (!inclusive.HasPoint(point) || playerBarBounds.HasPoint(point)) return false;
        foreach (var marker in markers)
            if (marker.Position.DistanceSquaredTo(point) < ArrowSpacing * ArrowSpacing - roundingMargin)
                return false;
        return true;
    }

    public override void _Draw()
    {
        foreach (var marker in markers)
        {
            DrawSetTransform(marker.Position, marker.Direction.Angle());
            DrawColoredPolygon(Arrow, teamColor);
            DrawPolyline(Outline, OutlineColor, 3f, antialiased: true);
        }
    }
}
