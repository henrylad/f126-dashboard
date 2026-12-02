using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PitWall.Core.Live;
using PitWall.Server.Configuration;
using PitWall.Server.Realtime;
using PitWall.Server.Storage;
using PitWall.Simulator;

namespace PitWall.Server.Tests;

/// <summary>A whole race through the server, as the game sends it: every lap must be kept.</summary>
public sealed class FullRaceTests
{
    [Fact]
    public void A_whole_race_keeps_every_lap()
    {
        var options = Options.Create(new PitWallOptions { Source = TelemetrySource.Sim, SaveLaps = false });
        var hub = new TelemetryHub(options, TimeProvider.System, new LapLibrary(options, TimeProvider.System, NullLogger<LapLibrary>.Instance),
            NullLogger<TelemetryHub>.Instance);
        const int laps = 12;
        var sim = new RaceSimulator(new Random(7), totalLaps: laps);

        foreach (var packet in sim.Start()) hub.Ingest(packet);
        for (var tick = 0; tick < (laps + 1) * 100 * RaceSimulator.TickHz; tick++)
        {
            foreach (var packet in sim.Tick()) hub.Ingest(packet);
            if (tick % 2 == 0) hub.Tick();
        }

        var history = hub.Field()!.History.Single(h => h.IsPlayer);
        Assert.True(history.Laps.Count >= laps, $"the game timed {history.Laps.Count} laps");
        Assert.True(hub.Frames().Count >= laps - 1, $"kept frames of {hub.Frames().Count} laps");
    }
}
