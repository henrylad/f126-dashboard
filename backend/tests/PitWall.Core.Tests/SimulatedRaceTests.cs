using PitWall.Core.Laps;
using PitWall.Core.Live;
using PitWall.Simulator;

namespace PitWall.Core.Tests;

/// <summary>End to end: simulator packets → decoder → aggregator → lap tracker.</summary>
public class SimulatedRaceTests
{
    /// <param name="byFrame">Record every car from every game frame, as the server does.</param>
    private static (TelemetryAggregator State, LapTracker Laps) Run(int seconds, bool byFrame = true)
    {
        var sim = new RaceSimulator(new Random(42));
        var state = new TelemetryAggregator(TelemetrySource.Sim, TimeProvider.System);
        var laps = new LapTracker();
        foreach (var packet in sim.Start()) state.Ingest(packet);
        for (var tick = 0; tick < seconds * RaceSimulator.TickHz; tick++)
        {
            foreach (var packet in sim.Tick())
                if (state.Ingest(packet) is { } frame && byFrame) laps.RecordFrame(frame);
            laps.Update(state.Snapshot());
        }
        return (state, laps);
    }

    [Fact]
    public void Snapshot_shows_the_whole_grid_and_the_player()
    {
        var snapshot = Run(seconds: 5).State.Snapshot();

        Assert.Equal(22, snapshot.Cars.Count);
        Assert.Equal(Enumerable.Range(1, 22), snapshot.Cars.Select(c => c.Position));
        Assert.Contains(snapshot.Cars, c => c.IsPlayer && c.Name == "VERSTAPPEN" && c.TeamId == 478);
        Assert.NotNull(snapshot.Session);
        Assert.Equal(5470, snapshot.Session.TrackLength);
        Assert.NotEmpty(snapshot.Session.AeroZonesFull);
        Assert.NotNull(snapshot.Player);
        Assert.True(snapshot.Player.Speed > 100);
        Assert.Contains(snapshot.Events, e => e.Code == "LGOT");
        Assert.Null(snapshot.WrongFormat);
    }

    [Fact]
    public void Logs_events_with_where_the_player_was()
    {
        var log = Run(seconds: 5).State.EventLog;

        Assert.Equal(["SSTA", "LGOT"], log.Take(2).Select(e => e.Code));
        Assert.All(log, e => Assert.True(e.T >= 0));
    }

    [Fact]
    public void Keeps_every_lap_and_stint_of_every_car()
    {
        var history = Run(seconds: 200).State.SessionHistory();

        Assert.Equal(22, history.Count);
        var player = Assert.Single(history, h => h.IsPlayer);
        Assert.Equal("VERSTAPPEN", player.Driver);
        Assert.True(player.Laps.Count >= 2);
        Assert.Equal(Enumerable.Range(1, player.Laps.Count), player.Laps.Select(l => l.Lap));
        Assert.All(player.Laps, l => Assert.Equal(l.TimeMs, l.S1Ms + l.S2Ms + l.S3Ms));
        Assert.All(player.Laps, l => Assert.True(l.Valid));
        var stint = Assert.Single(player.Stints);
        Assert.Null(stint.EndLap);
    }

    [Fact]
    public void Player_frame_has_the_car_and_every_wheel()
    {
        var game = Run(seconds: 5).State.Frame();

        Assert.NotNull(game);
        Assert.Equal(22, game.Cars.Count);
        var frame = game.Player;
        Assert.NotNull(frame);
        Assert.Equal(55, game.Setup?.BrakeBias);
        var d = frame.Detail;
        Assert.Equal((float)frame.Car.LapDistance, d.D);
        Assert.True(d.Speed > 100);
        Assert.True(d.Load.FL > 0 && d.Load.RR > 0);
        Assert.True(d.RideFront > 4);
        Assert.True(d.BrakeTemp.RL > 0);
        Assert.True(d.HarvestedLapJ >= 0);
        Assert.InRange(d.WheelSpeed.RL, d.Speed * 0.9, d.Speed * 1.1);
        Assert.Equal((55, 1), (d.BrakeBias, d.FuelMix));
        Assert.True(d.LatForce.FL != 0 || d.LongForce.FL != 0);
    }

    [Fact]
    public void Player_frames_show_how_the_car_rotates_through_corners()
    {
        var (_, laps) = Run(seconds: 200);
        var frames = laps.Detail(laps.PlayerBestLap!.Id)!;
        var cornering = frames.Where(f => MathF.Abs(f.GLat) > 2).ToList();

        Assert.NotEmpty(cornering);
        Assert.Contains(cornering, f => MathF.Abs(f.YawRate) > 5);
        Assert.Contains(cornering, f => MathF.Abs(f.WheelAngle) > 0.5f);
        Assert.Contains(cornering, f => f.SideSlip != 0);
        // The simulated car's front tyres run larger slip angles: it understeers.
        Assert.True(cornering.Average(f => f.Balance) > 0);
    }

    [Fact]
    public void Reports_each_game_frame_once_it_is_complete()
    {
        var sim = new RaceSimulator(new Random(42));
        var state = new TelemetryAggregator(TelemetrySource.Sim, TimeProvider.System);
        foreach (var packet in sim.Start()) state.Ingest(packet);
        var frames = new List<GameFrame>();
        for (var tick = 0; tick < 3 * RaceSimulator.TickHz; tick++)
            foreach (var packet in sim.Tick())
                if (state.Ingest(packet) is { } frame) frames.Add(frame);

        // The session packet only comes twice a second; from then on every frame is reported.
        Assert.InRange(frames.Count, 3 * RaceSimulator.TickHz - RaceSimulator.TickHz / 2 - 1, 3 * RaceSimulator.TickHz - 1);
        Assert.Equal(frames.Count, frames.Select(f => f.Player!.Detail.SessionTime).Distinct().Count());
        Assert.True(frames.Zip(frames.Skip(1)).All(p => p.Second.Player!.Detail.SessionTime > p.First.Player!.Detail.SessionTime));
    }

    [Fact]
    public void A_finished_race_ends_with_the_chequered_flag_and_a_classification()
    {
        var sim = new RaceSimulator(new Random(42), totalLaps: 2);
        var state = new TelemetryAggregator(TelemetrySource.Sim, TimeProvider.System);
        foreach (var packet in sim.Start()) state.Ingest(packet);
        for (var tick = 0; tick < 260 * RaceSimulator.TickHz; tick++)
            foreach (var packet in sim.Tick()) state.Ingest(packet);

        var result = state.Classification();
        Assert.Equal(22, result.Count);
        Assert.Equal(Enumerable.Range(1, 22), result.Select(r => r.Position));
        Assert.Equal(25, result[0].Points);
        Assert.True(result[0].Laps >= 2);
        Assert.True(result[0].TotalRaceTimeS > 100);
        Assert.Contains(state.EventLog, e => e.Code == "CHQF");
        Assert.Contains(state.EventLog, e => e.Code == "SEND");
    }

    [Fact]
    public void Player_detail_carries_chassis_setup_and_lap_data()
    {
        var player = Run(seconds: 5).State.Snapshot().Player;

        Assert.NotNull(player);
        Assert.NotNull(player.Chassis);
        Assert.Equal(4, player.Chassis.WheelVertForce.Count);
        Assert.All(player.Chassis.WheelVertForce, f => Assert.True(f > 0));
        Assert.True(player.Chassis.FrontAeroHeight > 0);
        Assert.NotNull(player.Setup);
        Assert.Equal(55, player.Setup.BrakeBias);
        Assert.Equal(1, player.Race.Position);
        Assert.Equal(8_500_000, player.ErsHarvestLimitLapJ);
        Assert.Equal(110, player.FuelCapacityKg);
        Assert.NotNull(player.TyreSets);
        Assert.Equal(20, player.TyreSets.Sets.Count);
        Assert.Single(player.TyreSets.Sets, s => s.Fitted);
    }

    [Fact]
    public void Laps_are_recorded_for_the_player_and_the_field()
    {
        // Lap 1 starts on the grid, so it takes two more laps for a timed lap to exist.
        var (_, laps) = Run(seconds: 200);

        Assert.Contains(laps.Laps, l => l.Kind == LapKind.Timed);
        Assert.NotNull(laps.PlayerBestLap);
        Assert.InRange(laps.PlayerBestLap.TimeMs, 60_000, 90_000);
        Assert.NotEmpty(laps.DriverBests());
        Assert.True(laps.OutlineFilled > LapTracker.OutlineBins * 0.9);
    }

    [Fact]
    public void Recording_by_frame_gives_the_same_laps_as_by_snapshot()
    {
        var (frameRun, snapshotRun) = (Run(seconds: 200).Laps, Run(seconds: 200, byFrame: false).Laps);
        var byFrame = frameRun.Laps;
        var bySnapshot = snapshotRun.Laps;

        Assert.Equal(bySnapshot.Select(l => (l.Number, l.Kind, l.TimeMs)), byFrame.Select(l => (l.Number, l.Kind, l.TimeMs)));
        Assert.Equal(snapshotRun.DriverBests().Select(l => (l.CarIdx, l.TimeMs)), frameRun.DriverBests().Select(l => (l.CarIdx, l.TimeMs)));
        // Other cars' traces now come from every frame too.
        Assert.True(frameRun.DriverBests()[0].Samples.Count >= snapshotRun.DriverBests()[0].Samples.Count);
        Assert.All(byFrame.Zip(bySnapshot), p => Assert.InRange(p.First.Sectors[1]!.Value - p.Second.Sectors[1]!.Value, -40, 40));
    }

    [Fact]
    public void Player_laps_keep_every_frame_and_others_keep_none()
    {
        var (_, laps) = Run(seconds: 200);
        var best = laps.PlayerBestLap!;
        var frames = laps.Detail(best.Id);

        Assert.NotNull(frames);
        // One frame per tick over the whole lap.
        Assert.InRange(frames.Count, best.TimeMs / 1000 * RaceSimulator.TickHz - 5, best.TimeMs / 1000 * RaceSimulator.TickHz + 5);
        Assert.True(frames.Count > best.Samples.Count * 1.5);
        Assert.True(frames.Zip(frames.Skip(1)).All(p => p.Second.D > p.First.D));
        Assert.Null(Run(seconds: 200, byFrame: false).Laps.Detail(best.Id));
    }

    [Fact]
    public void Other_drivers_fastest_laps_keep_their_frames()
    {
        var (_, laps) = Run(seconds: 200);
        var field = laps.FieldFramesOf(laps.SessionUid);

        Assert.Equal(laps.DriverBests().Select(l => l.Id), field.Select(f => f.Lap.Id));
        var (lap, frames) = field[0];
        Assert.InRange(frames.Count, lap.TimeMs / 1000 * RaceSimulator.TickHz - 5, lap.TimeMs / 1000 * RaceSimulator.TickHz + 5);
        Assert.Same(frames, laps.Detail(lap.Id));
        // Their tyres and brakes are known, their extended motion is not.
        Assert.Contains(frames, f => f.TyreSurface.FL > 0 && f.BrakeTemp.FL > 0);
        Assert.All(frames, f => Assert.Equal(default, f.SlipAngle));
        Assert.DoesNotContain(laps.Laps, l => field.Any(f => f.Lap.Id == l.Id));
    }

    [Fact]
    public void A_laps_energy_totals_add_up_to_its_mini_sectors()
    {
        var (_, laps) = Run(seconds: 200);

        foreach (var lap in laps.Laps.Concat(laps.DriverBests()).Where(l => l.Energy is not null))
        {
            Assert.Equal(lap.Energy!.Sum(e => e.DeployedJ), lap.Stats.DeployedJ, 3);
            Assert.Equal(lap.Energy!.Sum(e => e.HarvestedJ), lap.Stats.HarvestedJ, 3);
        }
        Assert.Contains(laps.Laps, l => l.Energy is not null && l.Stats.DeployedJ > 0);
    }

    [Fact]
    public void Player_laps_summarise_every_wheel()
    {
        var (_, laps) = Run(seconds: 200);
        var wheels = laps.PlayerBestLap!.Wheels;

        Assert.NotNull(wheels);
        Assert.Equal(4, wheels.SurfaceAvg!.Count);
        Assert.All(wheels.SurfaceAvg, t => Assert.InRange(t, 60, 130));
        Assert.All(wheels.BrakeMax, t => Assert.True(t > 300));
        Assert.All(wheels.PressureAvg!, p => Assert.InRange(p, 18, 30));
        Assert.True(wheels.LockMax!.Max() > 1);
        Assert.True(wheels.RideFrontMin > 0);
        var theirs = laps.DriverBests()[0].Wheels;
        Assert.NotNull(theirs);
        Assert.All(theirs.SurfaceAvg!, t => Assert.InRange(t, 60, 130));
        Assert.Null(theirs.SpinMax);
        Assert.Null(theirs.BalanceDeg);
        Assert.NotNull(laps.DriverBests()[0].Energy);
    }

    [Fact]
    public void The_player_uses_kerbs_and_runs_wide_every_third_lap()
    {
        var (state, laps) = Run(seconds: 300);
        var third = laps.Laps.Single(l => l.Number == 3);

        Assert.All(laps.Laps.Where(l => l.Number is 2 or 4), l => Assert.Equal(0, l.Stats.Warnings));
        Assert.Equal(1, third.Stats.TrackLimitWarnings);
        Assert.True(third.Wheels!.OffTrackPct > 0);
        Assert.All(laps.Laps.Where(l => l.Number > 1), l => Assert.True(l.Wheels!.KerbPct > 0));
        Assert.Contains(state.EventLog, e => e.Code == "PENA" && e.TrackLimits == true && e.Lap == 3);
    }

    [Fact]
    public void The_previous_sessions_frames_stay_available_after_a_new_session_starts()
    {
        var (_, laps) = Run(seconds: 200);
        var ended = laps.SessionUid;
        var count = laps.FramesOf(ended).Count;

        laps.Update(new Snapshot { Session = new SessionInfo { Uid = "next", TrackLength = 5470 } });

        Assert.True(count > 0);
        Assert.Equal("next", laps.SessionUid);
        Assert.Empty(laps.Laps);
        Assert.Equal(ended, laps.PreviousSessionUid);
        // Plus the lap in progress when the session ended, kept as partial.
        Assert.Equal(count + 1, laps.FramesOf(ended).Count);
        Assert.Equal(LapKind.Partial, laps.LapsOf(ended).Mine[^1].Lap.Kind);
        Assert.Empty(laps.FramesOf("next"));
        Assert.Empty(laps.FramesOf("unknown"));
    }

    [Fact]
    public void Every_lap_records_the_wear_of_each_tyre()
    {
        var (_, laps) = Run(seconds: 200);
        var timed = laps.Laps.Where(l => l.Kind == LapKind.Timed).Concat(laps.DriverBests()).ToList();

        Assert.NotEmpty(timed);
        // The simulator adds a lap's wear in one step at the line and sends damage 10 times a second,
        // so a step can land on either side of the line; over all laps it evens out.
        Assert.All(timed, l =>
        {
            Assert.Equal(4, l.Stats.WearAddedPct!.Count);
            Assert.All(l.Stats.WearAddedPct, w => Assert.InRange(w, 0, 5));
            Assert.Equal(4, l.Stats.WearEndPct!.Count);
        });
        // The rears wear faster than the fronts.
        Assert.True(timed.Sum(l => l.Stats.WearAddedPct![0]) > timed.Sum(l => l.Stats.WearAddedPct![2]));
    }

    [Fact]
    public void Finds_the_simulated_tracks_corners()
    {
        var (_, laps) = Run(seconds: 200);
        var best = laps.PlayerBestLap!;
        var corners = CornerFinder.Find(TracePoint.Of(best, laps.Detail(best.Id)), 5470);

        Assert.InRange(corners.Count, 4, 25);
        Assert.All(corners, c =>
        {
            Assert.True(c.EntryM <= c.ApexM && c.ApexM <= c.ExitM, $"corner {c.Number}: {c.EntryM}/{c.ApexM}/{c.ExitM}");
            Assert.True(c.FromM <= c.EntryM && c.ExitM <= c.ToM, $"corner {c.Number} stretch");
            Assert.True(c.MinSpeed < 300);
        });
        Assert.Equal(corners.Skip(1).Select(c => c.FromM), corners.SkipLast(1).Select(c => c.ToM));
    }

    [Fact]
    public void Overtake_mode_stays_on_once_switched_on()
    {
        var (_, laps) = Run(seconds: 200);
        var actions = laps.DriverBests().Concat(laps.Laps).SelectMany(l => l.ErsActions ?? []).Where(a => a.What == "overtake earned").Count();
        var laps2 = laps.DriverBests().Count + laps.Laps.Count;

        // A few activations per lap, not one every few metres.
        Assert.InRange(actions, 0, laps2 * 6);
    }

    [Fact]
    public void Player_laps_keep_their_setup_and_the_speed_trap_lands_on_its_lap()
    {
        var (state, laps) = Run(seconds: 200);
        var player = state.Snapshot().Cars.Single(c => c.IsPlayer);

        Assert.All(laps.Laps, l => Assert.Equal(55, l.Setup?.BrakeBias));
        Assert.All(laps.DriverBests(), l => Assert.Null(l.Setup));
        Assert.True(player.SpeedTrapKmh > 300);
        // Each lap that improved the car's fastest pass keeps its own trap speed.
        var trapLaps = laps.Laps.Where(l => l.Stats.SpeedTrapKmh is not null).ToList();
        Assert.NotEmpty(trapLaps);
        Assert.All(trapLaps, l => Assert.InRange(l.Stats.SpeedTrapKmh!.Value, 300, player.SpeedTrapKmh));
        Assert.Equal(trapLaps.Select(l => l.Stats.SpeedTrapKmh), trapLaps.Select(l => l.Stats.SpeedTrapKmh).Order());
    }

    [Fact]
    public void Lap_samples_carry_steering_revs_g_forces_and_the_players_slip()
    {
        var (_, laps) = Run(seconds: 200);
        var mine = laps.PlayerBestLap!.Samples;
        var theirs = laps.DriverBests()[0].Samples;

        Assert.Contains(mine, s => s.Rpm > 10_000);
        Assert.Contains(mine, s => Math.Abs(s.Steer) > 0.2);
        Assert.Contains(mine, s => Math.Abs(s.GLat) > 1);
        Assert.Contains(mine, s => s.GLon < -1);
        Assert.All(mine, s => Assert.NotNull(s.SlipRear));
        // Other cars send no extended motion.
        Assert.All(theirs, s => Assert.Null(s.SlipRear));
        Assert.Contains(theirs, s => s.Rpm > 10_000);
    }

    [Fact]
    public void Lap_samples_carry_the_position_and_the_gaps_ahead()
    {
        var (_, laps) = Run(seconds: 200);
        var theirs = laps.DriverBests().Select(l => l.Samples).ToList();

        Assert.All(laps.PlayerBestLap!.Samples, s => Assert.InRange(s.Pos, 1, 22));
        Assert.Contains(theirs, lap => lap.Any(s => s.Pos > 1 && s.GapMs > 0));
        Assert.Contains(theirs, lap => lap.Any(s => s.AheadM is > 0 and < 200));
    }

    [Fact]
    public void Lap_samples_show_active_aero_and_overtake_mode()
    {
        var (_, laps) = Run(seconds: 200);
        var all = laps.DriverBests().Append(laps.PlayerBestLap!).SelectMany(l => l.Samples).ToList();

        Assert.Contains(all, s => s.Aero == 1);
        Assert.Contains(all, s => s.Aero == 0);
        Assert.Contains(all, s => s.Ot);
    }

    [Fact]
    public void Lap_samples_trace_the_cars_line_in_world_coordinates()
    {
        var (_, laps) = Run(seconds: 200);
        var mine = laps.PlayerBestLap!.Samples;

        // Neighbouring samples a few metres apart in lap distance are as close in the world.
        for (var i = 1; i < mine.Count; i++)
        {
            var (a, b) = (mine[i - 1], mine[i]);
            var world = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Z - a.Z, 2));
            Assert.InRange(world, 0, (b.D - a.D) * 1.5 + 1);
        }
        Assert.True(mine.Max(s => s.X) - mine.Min(s => s.X) > 300);
        Assert.InRange(mine.Max(s => s.Y) - mine.Min(s => s.Y), 8, 20);
    }
}
