using System.Security.Cryptography;

static void Check(bool value, string condition)
{
    if (!value) throw new Exception(condition);
}

var key = RandomNumberGenerator.GetBytes(32);
var other = RandomNumberGenerator.GetBytes(32);
var hex = Convert.ToHexString(key);
var challenge = InviteProtocol.Challenge();
var packet = InviteProtocol.Respond(challenge, "friend-A", key);
var allowlist = InviteProtocol.ReadAllowlist($"{{\"friend-A\":\"{hex}\"}}");
byte[] Lookup(string id) => allowlist.GetValueOrDefault(id);
Check(InviteProtocol.Verify(packet, challenge, Lookup) == "friend-A", "valid proof");
Check(challenge.Length == 34 && challenge[0] == 1 && challenge[1] == 1, "challenge type, version and length");
byte[] header = [2, 1, 8, .. "friend-A"u8];
Check(packet.AsSpan(0, header.Length).SequenceEqual(header) &&
      packet.AsSpan(header.Length).SequenceEqual(HMACSHA256.HashData(key, (byte[])[.. challenge, .. header])),
      "response format and signed bytes");
Check(InviteProtocol.Respond([1, 2, .. challenge[2..]], "friend-A", key) == null, "unsupported version");
Check(!InviteProtocol.ValidId("a\n") && !InviteProtocol.ValidId(new string('a', 33)) &&
      !InviteProtocol.ValidId("é") && InviteProtocol.ValidId(new string('a', 32)), "ASCII identity bounds");
Check(InviteProtocol.Verify(packet, InviteProtocol.Challenge(), Lookup) == null, "fresh challenge");
Check(InviteProtocol.Verify(packet, challenge, _ => other) == null, "wrong key");
Check(InviteProtocol.Verify(packet, challenge, _ => null) == null, "revoked key");
Check(InviteProtocol.Verify(InviteProtocol.Respond(challenge, "Friend-A", key), challenge, Lookup) == null, "case-sensitive IDs");
foreach (byte[] invalid in new byte[][] { [], packet[..^1], [.. packet, 0], new byte[5000], [1, 2, .. packet[2..]] })
    Check(InviteProtocol.Verify(invalid, challenge, Lookup) == null, "malformed response");
foreach (var invalid in new[] { "{}", $"{{\"a\":\"{hex}\",\"a\":\"{hex}\"}}",
             $"{{\"a\":\"{hex}\",\"b\":\"{hex.ToLowerInvariant()}\"}}", $"{{\"a\\n\":\"{hex}\"}}", "{\"a\":\"x\"}" })
{
    try { InviteProtocol.ReadAllowlist(invalid); }
    catch (FormatException) { continue; }
    throw new Exception("Invalid allowlist accepted");
}

var seats = new LobbySeats(2);
Check(seats.Reserve(10, "a") && seats.Owner == 0 && seats.Admit(10), "first admission");
Check(!seats.Reserve(11, "a"), "duplicate identity");
seats.Release(11);
Check(seats.Owner == 10 && seats.Reserve(12, "b") && !seats.Reserve(13, "c"), "last seat reservation");
seats.Release(12);
Check(seats.Reserve(13, "c") && seats.Admit(13), "seat released after timeout");
seats.Release(10);
Check(seats.Owner == 13 && seats.Reserve(14, "a") && seats.Admit(14) && seats.Owner == 13, "ordered succession");
var settings = new GameModeSettings { PointsToWin = 100 };
Check(settings.Valid(), "valid settings");
Check(!settings.EscalatingDraft && settings.Draws(8) == settings.CardsPerRound, "fixed draws");
settings.EscalatingDraft = true;
Check(Enumerable.Range(1, 9).Select(settings.Draws).SequenceEqual(new[] { 4, 3, 3, 4, 4, 5, 5, 6, 6 }), "escalating draws");
Check(settings.Valid() && !settings.ChaosDraft && settings.PointsToWin == 100, "independent draft and host score");
settings.CardsPerRound = -1;
Check(!settings.Valid(), "invalid draw count");
settings.CardsPerRound = 1;
settings.BattleRoyaleStartDelaySeconds = float.NaN;
Check(!settings.Valid(), "non-finite timer");
settings.BattleRoyaleStartDelaySeconds = 0;
settings.PlayerLimit = 0;
Check(!settings.Valid(), "invalid player limit");
Console.WriteLine("PASS invite format, proofs, replay rejection, reservations, capacity, ownership and settings");
