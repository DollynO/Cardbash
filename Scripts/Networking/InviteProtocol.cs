using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

internal static class InviteProtocol
{
    internal static bool ValidId(string id) => id is { Length: >= 1 and <= 32 } &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    internal static byte[] Key(string hex) => hex is { Length: 64 } && hex.All(Uri.IsHexDigit)
        ? Convert.FromHexString(hex) : null;

    internal static Dictionary<string, byte[]> ReadAllowlist(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in doc.RootElement.EnumerateObject())
        {
            var hex = entry.Value.GetString();
            if (!ValidId(entry.Name) || Key(hex) is not {} key ||
                !keys.Add(hex) || !result.TryAdd(entry.Name, key))
                throw new FormatException("Invalid invitation list.");
        }
        if (result.Count == 0) throw new FormatException("Empty invitation list.");
        return result;
    }

    internal static byte[] Challenge() => [1, 1, .. RandomNumberGenerator.GetBytes(32)];

    internal static byte[] Respond(byte[] challenge, string id, byte[] key)
    {
        if (challenge is not { Length: 34 } || challenge[0] != 1 || challenge[1] != 1 ||
            !ValidId(id) || key is not { Length: 32 }) return null;
        byte[] header = [2, 1, (byte)id.Length, .. Encoding.ASCII.GetBytes(id)];
        return [.. header, .. HMACSHA256.HashData(key, (byte[])[.. challenge, .. header])];
    }

    internal static string Verify(byte[] packet, byte[] challenge, Func<string, byte[]> lookup)
    {
        if (packet is not { Length: >= 36 and <= 67 } || packet[0] != 2 || packet[1] != 1 ||
            packet.Length != 35 + packet[2]) return null;
        var id = Encoding.ASCII.GetString(packet, 3, packet[2]);
        if (!ValidId(id)) return null;
        var expected = Respond(challenge, id, lookup(id));
        return expected != null && CryptographicOperations.FixedTimeEquals(packet, expected) ? id : null;
    }
}

internal sealed class LobbySeats(int capacity)
{
    private readonly Dictionary<long, string> pending = new();
    private readonly List<(long peer, string id)> members = new();
    internal long Owner => members.Count == 0 ? 0 : members[0].peer;
    internal int Occupancy => members.Count + pending.Count;
    internal int Limit { get; set; } = capacity;
    internal int Capacity { get; } = capacity;
    internal bool Reserve(long peer, string id) =>
        Occupancy < Limit && !pending.ContainsValue(id) &&
        !members.Any(m => m.id == id || m.peer == peer) && pending.TryAdd(peer, id);

    internal bool Admit(long peer)
    {
        if (!pending.Remove(peer, out var id)) return false;
        members.Add((peer, id));
        return true;
    }

    internal void Release(long peer)
    {
        pending.Remove(peer);
        members.RemoveAll(m => m.peer == peer);
    }
}
