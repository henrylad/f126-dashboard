using PitWall.Core.Laps;
using PitWall.Core.Live;
using PitWall.Simulator;
using PitWall.Telemetry;

namespace PitWall.Core.Tests;

/// <summary>
/// Odd values in a packet must never throw: the server would lose the whole session.
/// A simulated race has bytes of some packets changed at random, and every packet still
/// has to go through the aggregator and the lap tracker.
/// </summary>
public class RobustnessTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Odd_bytes_in_packets_never_throw(int seed)
    {
        var random = new Random(seed);
        var sim = new RaceSimulator(new Random(seed), totalLaps: 5);
        var state = new TelemetryAggregator(TelemetrySource.Sim, TimeProvider.System);
        var laps = new LapTracker();

        void Feed(byte[] packet)
        {
            if (random.NextDouble() < 0.03)
            {
                packet = (byte[])packet.Clone();
                for (var k = random.Next(1, 5); k > 0; k--)
                    packet[random.Next(PacketCodec.HeaderSize, packet.Length)] = (byte)random.Next(256);
                // The game reports no player (255) while spectating.
                if (random.NextDouble() < 0.1) packet[PacketCodec.HeaderSize - 2] = 255;
            }
            if (state.Ingest(packet) is { } frame) laps.RecordFrame(frame);
        }

        foreach (var packet in sim.Start()) Feed(packet);
        for (var tick = 0; tick < 300 * RaceSimulator.TickHz; tick++)
        {
            foreach (var packet in sim.Tick()) Feed(packet);
            if (tick % 2 == 0)
            {
                laps.Update(state.Snapshot());
                laps.TakeDelta();
            }
        }
        Assert.NotEmpty(laps.Laps);
    }
}
