using Godot;
using System;

public partial class HealthBar : ProgressBar
{

    [Export] private Label _label;
    private Vector2 _displayed = new(float.NaN, float.NaN);
    // Called when the node enters the scene tree for the first time.
    public override void _Ready()
    {
    }

    public void SetHealth(float current, float max)
    {
        var health = new Vector2(current, max);
        if (_displayed == health) return;
        _displayed = health;
        this.MaxValue = max;
        this.Value = current;
        _label.Text = $"{current}/{max}";
    }
}
