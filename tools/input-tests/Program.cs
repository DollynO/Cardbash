using CardBase.InputSync;
using System.Runtime.CompilerServices;

static void Check(bool valid, [CallerArgumentExpression(nameof(valid))] string expression = "")
{
    if (!valid) throw new Exception(expression);
}

static Motor Step(Motor state, Controls input) => state.Step(input);
static Motor At(int x) => new(x * 127, 200 * 127);

var right = Controls.Sample(1, 0);
var left = Controls.Sample(-1, 0, true);
Check(Controls.Sample(1, 1).Valid && At(100).Step(left) == At(95));
var host = new HostTimeline<Controls>();
var packet = Wire.Input(4, [right, left]);
Check(!Wire.Receive(1, 1, packet, host, 4));
Check(!Wire.Receive(3, 2, packet, host, 4));
Check(!Wire.Receive(2, 2, packet[..^1], host, 4));
foreach (var index in new[] { 0, 4, 6, 12, 14 })
{
    var bad = packet.ToArray();
    bad[index] = (byte)(index == 12 ? 128 : 99);
    Check(!Wire.Receive(2, 2, bad, host, 4));
}
Check(Wire.Receive(2, 2, packet, host, 4));
Check(host.Queue(3, [left]) && host.Queue(1, [right]));
Check(!host.Queue(181, [right]));
Check(host.Advance() == default && host.Advance() == default && host.Ack == 0);
Check(host.Advance() == right && host.Advance() == default && host.Ack == 2);
Check(host.Advance() == right && host.Advance() == left);
Check(!host.Queue(4, [right]) && host.Advance() == default && host.Ack == 4);
Check(host.Queue(24, Enumerable.Repeat(right, 16).ToArray()));
Check(host.Advance() == right && host.Ack == 13);

Actor[] actors = [new(1, 20, At(100)), new(2, 4, At(400))];
var world = Wire.World(20, Profile.ReliableUdp, actors);
Check(Wire.ReadWorld(1, world, out int tick, out var mode, out var read));
Check(tick == 20 && mode == Profile.ReliableUdp && read.SequenceEqual(actors));
Check(!Wire.ReadWorld(2, world, out _, out _, out _));
Check(!Wire.ReadWorld(1, world[..^1], out _, out _, out _));
foreach (var index in new[] { 4, 6, 7, 23 })
{
    var bad = world.ToArray();
    bad[index] = 100;
    Check(!Wire.ReadWorld(1, bad, out _, out _, out _));
}

var client = new Prediction<Motor,Controls>();
client.Restore(1, 0, At(100), Step);
for (int i = 1; i <= 105; i++) client.Predict(i is 103 or 104 ? right : default, Step);
Check(client.Restore(110, 102, At(200), Step) && client.Present == At(206) && client.Pending == 3);
Check(!client.Restore(110, 103, At(200), Step) && !client.Restore(111, 101, At(200), Step));
Check(!client.Restore(111, 106, At(200), Step));
Check(client.Restore(111, 102, At(300), Step) && client.Present == At(306) && client.Corrections == 2);
Check(client.Restore(112, 102, At(300), Step) && client.Corrections == 2);

client = new();
host = new();
var actual = At(300);
client.Restore(1, 0, actual, Step);
while (!client.Full) client.Predict(right, Step);
Check(client.Pending == 180 && host.Queue(180, client.Batch(4)));
for (int i = 0; i < 14; i++) actual = actual.Step(host.Advance());
Check(host.Ack == 180 && client.Restore(181, host.Ack, actual, Step) && !client.Full);

var random = new Random(1234);
var packets = new List<(int Arrival, byte[] Data)>();
for (int i = 182; i <= 2200; i++)
{
    if (i <= 2100) client.Predict(random.Next(2) == 1 ? right : left, Step);
    if (client.Pending > 0 && random.NextDouble() > 0.3)
        packets.Add((i + random.Next(8), Wire.Input(client.Latest, client.Batch(4))));
    foreach (var item in packets.Where(p => p.Arrival == i).ToArray())
    {
        Wire.Receive(2, 2, item.Data, host, 4);
        packets.Remove(item);
    }
    actual = actual.Step(host.Advance());
    if (i % 3 == 0 && random.NextDouble() > 0.25)
        Check(client.Restore(i, host.Ack, actual, Step));
}
Check(client.Pending == 0 && client.Present == actual && host.Ack == client.Latest);
Console.WriteLine("PASS protocol, sequencing, reconciliation, starvation, seeded loss and jitter");
