using Godot;

public partial class ArenaCanvas : Control
{
    internal ArenaEditor Editor;
    public override void _Draw() => Editor.Overlay(this);
}
