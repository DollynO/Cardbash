using System;
using System.Collections.Generic;
using static System.Buffers.Binary.BinaryPrimitives;

namespace CardBase.InputSync;

public readonly record struct Actor(int Id, int Ack, Motor State);

public static class Wire
{
    // CBIS, version, kind, count, profile, tick or last sequence.
    private static byte[] Header(byte kind, int count, Profile mode, int sequence, int stride)
    {
        if (count is < 1 or > 16 || sequence < 1 || !Enum.IsDefined(mode)) throw new ArgumentException();
        var data = new byte[12 + count * stride];
        "CBIS"u8.CopyTo(data);
        data[4] = 1;
        data[5] = kind;
        data[6] = (byte)count;
        data[7] = (byte)mode;
        WriteInt32LittleEndian(data.AsSpan(8), sequence);
        return data;
    }

    private static bool Valid(ReadOnlySpan<byte> data, byte kind, int stride) =>
        data.Length >= 12 && data.StartsWith("CBIS"u8) && data[4] == 1 && data[5] == kind &&
        data[6] is >= 1 and <= 16 && data.Length == 12 + stride * data[6] && data[7] <= 2;

    public static byte[] Input(int last, Controls[] batch)
    {
        var data = Header(1, batch.Length, 0, last, 3);
        int i = 12;
        foreach (var input in batch)
        {
            data[i++] = (byte)input.X;
            data[i++] = (byte)input.Y;
            data[i++] = (byte)(input.Sprint ? 1 : 0);
        }
        return data;
    }

    public static bool Receive(int sender, int owner, byte[] data, HostTimeline<Controls> stream, int limit)
    {
        if (sender <= 1 || sender != owner || !Valid(data, 1, 3) || data[7] != 0 || data[6] > limit) return false;
        var batch = new Controls[data[6]];
        for (int i = 0; i < batch.Length; i++)
        {
            int offset = 12 + i * 3;
            batch[i] = new((sbyte)data[offset], (sbyte)data[offset+1], data[offset+2] == 1);
            if (!batch[i].Valid || data[offset+2] > 1) return false;
        }
        return stream.Queue(ReadInt32LittleEndian(data.AsSpan(8)), batch);
    }

    public static byte[] World(int tick, Profile mode, Actor[] actors)
    {
        var data = Header(2, actors.Length, mode, tick, 16);
        int i = 12;
        foreach (var actor in actors)
        {
            WriteInt32LittleEndian(data.AsSpan(i), actor.Id);
            WriteInt32LittleEndian(data.AsSpan(i+4), actor.Ack);
            WriteInt32LittleEndian(data.AsSpan(i+8), actor.State.X);
            WriteInt32LittleEndian(data.AsSpan(i+12), actor.State.Y);
            i += 16;
        }
        return data;
    }

    public static bool ReadWorld(int sender, byte[] data, out int tick, out Profile mode, out Actor[] actors)
    {
        tick = 0;
        mode = default;
        actors = null;
        if (sender != 1 || !Valid(data, 2, 16)) return false;
        tick = ReadInt32LittleEndian(data.AsSpan(8));
        mode = (Profile)data[7];
        var ids = new HashSet<int>();
        var result = new Actor[data[6]];
        for (int i = 0; i < result.Length; i++)
        {
            var row = data.AsSpan(12 + i * 16);
            int id = ReadInt32LittleEndian(row), ack = ReadInt32LittleEndian(row[4..]);
            var state = new Motor(ReadInt32LittleEndian(row[8..]), ReadInt32LittleEndian(row[12..]));
            if (id <= 0 || !ids.Add(id) || ack < 0 || state.Clamp() != state) return false;
            result[i] = new(id, ack, state);
        }
        actors = result;
        return tick > 0 && ids.Contains(1);
    }
}
