using System;

namespace CardBase.InputSync;

public enum Profile : byte { Udp, ReliableUdp, WebSocketTcp }

public readonly record struct Controls(sbyte X, sbyte Y, bool Sprint = false)
{
    public bool Valid => X * X + Y * Y <= 127 * 127;

    public static Controls Sample(double x, double y, bool sprint = false)
    {
        var scale = 127 / Math.Max(1, Math.Sqrt(x * x + y * y));
        return new((sbyte)(x * scale), (sbyte)(y * scale), sprint);
    }
}

public readonly record struct Motor(int X, int Y)
{
    public Motor Clamp() => new(Math.Clamp(X, 16 * 127, 944 * 127), Math.Clamp(Y, 112 * 127, 524 * 127));
    public Motor Step(Controls input)
    {
        int speed = input.Sprint ? 5 : 3;
        return new Motor(X + speed * input.X, Y + speed * input.Y).Clamp();
    }
}
