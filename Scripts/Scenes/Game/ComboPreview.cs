using System.Collections.Generic;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.GameSettings;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts;

internal partial class ComboPreview : Control
{
    private readonly record struct HintRow(HBoxContainer Row, TextureRect Icon, Label Label);
    private readonly List<HintRow> cursorHints = new();
    private readonly List<Label> worldHints = new();
    private readonly VBoxContainer cursorPanel = new() { MouseFilter = MouseFilterEnum.Ignore };

    public override void _Ready()
    {
        Name = "ComboPreview";
        MouseFilter = MouseFilterEnum.Ignore;
        AddChild(cursorPanel);
    }

    internal void UpdatePreview(GameManager match, PlayerCharacter player)
    {
        var cursorCount = 0;
        var worldCount = 0;
        if (match.Phase == MatchPhase.Combat && player is { IsTargetable: true }
            && !DebugConsoleWindow.BlocksGameplayInput && player.TryGetComponent(out AimComponent aim))
        {
            var cursor = player.PlayerInput.ClientGlobalMousePosition;
            var transform = aim.GetCharacterCenterPoint().GlobalTransform;
            var canvas = GetViewport().GetCanvasTransform();
            var terrain = player.GetWorld2D().DirectSpaceState;
            IList<PlayerCharacter> players = null;
            for (var slot = 0; slot < AbilityComponent.SlotCount; slot++)
            {
                var ability = player.AbilityComponent.GetNetAbility(slot);
                var rule = ability == null ? null : CombatCombos.GetRule(ability.GUID);
                if (rule == null || rule.Aim == ComboAim.None) continue;
                var config = GameplayConfigManager.GetEntry(GameplayConfigKind.Ability, ability.GUID);
                if (config == null || (rule.HitDamageType is { } type && config.DamageType != (int)type)) continue;
                var ground = rule.Aim == ComboAim.GroundCircle;
                var origin = ground ? aim.GetPlayerMouesPosition(config.GetParam("range", 500f)) : transform.Origin;
                var nearestDistance = float.PositiveInfinity;
                string nearestHint = null;
                foreach (var target in players ??= match.GetPlayers())
                {
                    if (target == player || !CombatTargeting.ShouldAbilityAffect(player, target)) continue;
                    var point = target.GlobalPosition;
                    var offset = ground ? point - origin : (point - origin).Rotated(-transform.Rotation);
                    if (!Contains(rule.Aim, config, offset)) continue;
                    var hint = rule.Evaluate(new ComboTarget(config, ability.SkillLevel, target.BuffManagerComponent)).Hint;
                    if (hint == null || !CanReach(terrain, origin, point)) continue;

                    if (ground)
                    {
                        AddWorldHint(worldCount++, hint, canvas * point);
                        continue;
                    }

                    var distance = point.DistanceSquaredTo(cursor);
                    if (distance >= nearestDistance) continue;
                    nearestDistance = distance;
                    nearestHint = $"{target.PlayerName} · {hint}";
                }

                if (nearestHint != null)
                {
                    var icon = rule.PreviewIconPath == null ? ability.Icon : IconLoader.Instance.LoadImage(rule.PreviewIconPath);
                    AddCursorHint(cursorCount++, nearestHint, icon);
                }
            }

            if (cursorCount > 0)
                cursorPanel.Position = ClampToViewport(canvas * cursor + new Vector2(18, 20), cursorPanel.GetCombinedMinimumSize());
        }

        for (var i = cursorCount; i < cursorHints.Count; i++) cursorHints[i].Row.Hide();
        for (var i = worldCount; i < worldHints.Count; i++) worldHints[i].Hide();
    }

    private static bool Contains(ComboAim aim, GameplayConfigEntry config, Vector2 offset)
    {
        if (aim == ComboAim.Beam)
        {
            var range = config.GetParam("rayRange", 400f);
            var width = config.GetParam("rayWidth", 32f);
            if (width <= 0f) width = range * 0.2f;
            return offset.Y >= 0 && offset.Y <= range && Mathf.Abs(offset.X) <= width * 0.5f;
        }

        var radius = config.GetParam("radius", 0f);
        if (radius <= 0 || offset.LengthSquared() > radius * radius) return false;
        var angle = config.GetParam("angle", 360f);
        var heading = Vector2.Down.Rotated(Mathf.DegToRad(config.GetParam("angleOffset", 0f)));
        return angle >= 360f || Mathf.Abs(heading.AngleTo(offset)) <= Mathf.DegToRad(angle) * 0.5f;
    }

    private static bool CanReach(PhysicsDirectSpaceState2D space, Vector2 origin, Vector2 target)
    {
        if (origin.IsEqualApprox(target)) return true;
        using var query = PhysicsRayQueryParameters2D.Create(origin, target, CombatCollisionLayers.World | CombatCollisionLayers.Wall);
        return space.IntersectRay(query).Count == 0;
    }

    private void AddCursorHint(int index, string text, Texture2D texture)
    {
        if (index == cursorHints.Count)
        {
            var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            var icon = new TextureRect
            {
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new Vector2(22, 22),
                MouseFilter = MouseFilterEnum.Ignore
            };
            var label = CreateLabel();
            row.AddChild(icon);
            row.AddChild(label);
            cursorPanel.AddChild(row);
            cursorHints.Add(new HintRow(row, icon, label));
        }

        var hint = cursorHints[index];
        hint.Icon.Texture = texture;
        hint.Label.Text = text;
        hint.Row.Show();
    }

    private void AddWorldHint(int index, string text, Vector2 target)
    {
        if (index == worldHints.Count)
        {
            var label = CreateLabel();
            AddChild(label);
            worldHints.Add(label);
        }

        var hint = worldHints[index];
        hint.Text = text;
        var size = hint.GetCombinedMinimumSize();
        hint.Position = ClampToViewport(target - new Vector2(size.X * 0.5f, 64), size);
        hint.Show();
    }

    private Vector2 ClampToViewport(Vector2 position, Vector2 size)
    {
        var limit = (GetViewportRect().Size - size - new Vector2(8, 8)).Max(Vector2.Zero);
        return position.Clamp(Vector2.Zero, limit);
    }

    private static Label CreateLabel()
    {
        var label = new Label { MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", 22);
        label.AddThemeColorOverride("font_color", new Color("d9f4ff"));
        label.AddThemeColorOverride("font_outline_color", new Color("142035"));
        label.AddThemeConstantOverride("outline_size", 6);
        return label;
    }
}
