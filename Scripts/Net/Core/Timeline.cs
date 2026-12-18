using System;
using System.Collections.Generic;

namespace CardBase.InputSync;

public sealed class Prediction<TState, TInput>
{
    private readonly TInput[] history = new TInput[180];
    public int Latest { get; private set; }
    public int Ack { get; private set; }
    public int Tick { get; private set; }
    public int Pending => Latest - Ack;
    public bool Full => Pending == history.Length || Latest == int.MaxValue;
    public int Corrections { get; private set; }
    public TState Present { get; private set; }
    public TState Authority { get; private set; }

    public void Predict(TInput input, Func<TState,TInput,TState> step)
    {
        if (Full) throw new InvalidOperationException();
        history[++Latest % history.Length] = input;
        Present = step(Present, input);
    }

    public TInput[] Batch(int limit)
    {
        var batch = new TInput[Math.Min(limit, Pending)];
        for (int i = 0; i < batch.Length; i++)
            batch[i] = history[(Latest - batch.Length + 1 + i) % history.Length];
        return batch;
    }

    public bool Accepts(int tick, int ack) => tick > Tick && ack >= Ack && ack <= Latest;

    public bool Restore(int tick, int ack, TState state, Func<TState,TInput,TState> step)
    {
        if (!Accepts(tick, ack)) return false;
        Authority = state;
        Ack = ack;
        for (int i = 0; i < Pending; i++)
            state = step(state, history[(ack + i + 1) % history.Length]);
        if (Tick != 0 && !EqualityComparer<TState>.Default.Equals(state, Present)) Corrections++;
        Present = state;
        Tick = tick;
        return true;
    }
}

public sealed class HostTimeline<TInput>(int delay = 2)
{
    private readonly Dictionary<int,TInput> queue = new();
    private int newest;
    private int waiting = delay;
    public int Ack { get; private set; }

    public bool Queue(int last, TInput[] batch)
    {
        if (last <= Ack || last - Ack > 180 || batch.Length is < 1 or > 16 || last < batch.Length) return false;
        for (int i = 0; i < batch.Length; i++)
        {
            int id = last - batch.Length + i + 1;
            if (id > Ack) queue.TryAdd(id, batch[i]);
        }
        newest = Math.Max(newest, last);
        return true;
    }

    public TInput Advance()
    {
        if (newest == Ack) return default;
        if (waiting > 0) { waiting--; return default; }
        while (newest - Ack > 12) queue.Remove(++Ack);
        queue.Remove(++Ack, out var input);
        return input;
    }
}
