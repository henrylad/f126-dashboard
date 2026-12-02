using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PitWall.Core.Live;
using PitWall.Server.Configuration;
using PitWall.Server.Export;
using PitWall.Server.Realtime;
using PitWall.Server.Storage;
using PitWall.Simulator;

namespace PitWall.Server.Tests;

/// <summary>A session ends and the game moves on: the ended session must still export in full.</summary>
public sealed class SessionChangeTests
{
    private static TelemetryHub Hub()
    {
        var options = Options.Create(new PitWallOptions { Source = TelemetrySource.Sim, SaveLaps = false });
        return new TelemetryHub(options, TimeProvider.System, new LapLibrary(options, TimeProvider.System, NullLogger<LapLibrary>.Instance),
            NullLogger<TelemetryHub>.Instance);
    }

    private static void Drive(TelemetryHub hub, RaceSimulator sim, int seconds)
    {
        foreach (var packet in sim.Start()) hub.Ingest(packet);
        for (var tick = 0; tick < seconds * RaceSimulator.TickHz; tick++)
        {
            foreach (var packet in sim.Tick()) hub.Ingest(packet);
            // The broadcast runs at half the simulator's rate.
            if (tick % 2 == 0) hub.Tick();
        }
    }

    [Fact]
    public void An_ended_session_still_exports_its_field_and_frames_after_the_next_one_starts()
    {
        var hub = Hub();
        Drive(hub, new RaceSimulator(new Random(1)), seconds: 200);
        var ended = hub.Field()!;
        var frames = hub.Frames().Count;

        Drive(hub, new RaceSimulator(new Random(2)), seconds: 5);

        Assert.NotEqual(ended.SessionUid, hub.Field()!.SessionUid);
        var again = hub.Field(ended.SessionUid);
        Assert.NotNull(again);
        Assert.Equal(ended.History.Count, again.History.Count);
        Assert.True(again.Events.Count >= ended.Events.Count);
        Assert.True(frames > 0);
        // Plus the lap in progress when the session ended, kept as partial.
        Assert.Equal(frames + 1, hub.Frames(ended.SessionUid).Count);
        Assert.Empty(hub.Frames());
        Assert.Null(hub.Field("unknown"));

        // The dashboard can fetch the previous session's laps and last snapshot to export it.
        var previous = hub.PreviousSession();
        Assert.NotNull(previous);
        Assert.Equal(ended.SessionUid, previous.Laps.SessionUid);
        Assert.Equal(ended.SessionUid, previous.Held.Session?.Uid);
        Assert.NotNull(previous.Held.Player);
        Assert.NotEmpty(previous.Laps.Laps);
        Assert.NotEmpty(previous.Laps.DriverBests);

        // Other drivers' fastest laps at full rate, named as they were in that session.
        var (field, drivers) = hub.FieldFrames(ended.SessionUid);
        Assert.Equal(previous.Laps.DriverBests.Count, field.Count);
        Assert.All(field, f => Assert.True(f.Frames.Count > 1000));
        Assert.DoesNotContain("Car ", drivers.NameOf(field[0].Lap.CarIdx));
        Assert.Equal(field.Count, field.Select(f => drivers.LapLabel(f.Lap.CarIdx, f.Lap.Number)).Distinct().Count());
        Assert.Empty(hub.FieldFrames().Laps);
    }

    [Fact]
    public void Exports_every_lap_through_every_corner()
    {
        var hub = Hub();
        Drive(hub, new RaceSimulator(new Random(1)), seconds: 200);

        var (corners, summary) = CornersCsv.Build(hub.Corners());

        static Dictionary<string, string> Row(string header, string line) =>
            header.Split(',').Zip(line.Split(',')).ToDictionary(p => p.First, p => p.Second);
        var rows = corners.Skip(1).Select(l => Row(corners[0], l)).ToList();
        Assert.NotEmpty(rows);
        // The reference lap is your fastest: it has no delta to itself.
        Assert.Contains(rows, r => r["driver"] == "VERSTAPPEN" && r["lap"].StartsWith('L') && r["stretch_delta_ms"] == "0");
        // Other drivers' laps carry the labels field_frames.csv and the dashboard's files use.
        var (field, drivers) = hub.FieldFrames();
        var labels = field.Select(f => drivers.LapLabel(f.Lap.CarIdx, f.Lap.Number)).ToHashSet();
        Assert.Contains(rows, r => r["driver"] != "VERSTAPPEN" && labels.Contains(r["lap"]) && r["lap"].StartsWith(DriverLabels.Code(r["driver"]) + " L", StringComparison.Ordinal));
        Assert.All(rows.Where(r => r["driver"] != "VERSTAPPEN"), r => Assert.Contains(r["lap"], labels));
        Assert.Contains(rows, r => r["balance_apex_deg"] != "");
        var best = Row(summary[0], summary[^1]);
        Assert.Equal("theoretical best", best["corner"]);
        Assert.NotEqual("", best["best_stretch_ms"]);
        Assert.Equal(summary.Count - 2, rows.Select(r => r["corner"]).Distinct().Count());
    }

    [Fact]
    public void There_is_no_previous_session_before_the_first_one_ends()
    {
        var hub = Hub();
        Drive(hub, new RaceSimulator(new Random(1)), seconds: 5);

        Assert.Null(hub.PreviousSession());
    }
}
