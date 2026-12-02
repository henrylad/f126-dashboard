using PitWall.Core.Laps;
using PitWall.Core.Live;

namespace PitWall.Core.Tests;

public class LapTrackerTests
{
    private const double Len = 2500; // 25 mini sectors of 100 m
    private const double FrameMs = 1000.0 / 30;

    private static Snapshot Frame(string uid, IReadOnlyList<CarRow> cars, double sector2 = 0, double sector3 = 0, int safetyCar = 0) => new()
    {
        Session = new SessionInfo { Uid = uid, TrackLength = (int)Len, Sector2Start = sector2, Sector3Start = sector3, SafetyCar = safetyCar },
        Cars = cars,
    };

    /// <summary>Drives cars at constant speeds (m/s, per lap) and feeds 30 Hz snapshots.</summary>
    private static void Drive(LapTracker tracker, double[][] speeds, double seconds)
    {
        const double dt = 1.0 / 30;
        var dist = new double[speeds.Length];
        var lapStart = new double[speeds.Length];
        var lastLap = new long[speeds.Length];
        for (double t = 0; t <= seconds; t += dt)
        {
            var cars = speeds.Select((_, i) =>
            {
                var lap = (int)Math.Floor(dist[i] / Len) + 1;
                return new CarRow
                {
                    Idx = i, Lap = lap, LapDistance = dist[i] - (lap - 1) * Len, CurrentLapMs = (t - lapStart[i]) * 1000,
                    LastLapMs = lastLap[i], IsPlayer = i == 0, DriverStatus = 4,
                };
            }).ToList();
            tracker.Update(Frame("u", cars));

            for (var i = 0; i < speeds.Length; i++)
            {
                var before = (int)Math.Floor(dist[i] / Len);
                var speed = speeds[i][Math.Min(before, speeds[i].Length - 1)];
                dist[i] += speed * dt;
                if (Math.Floor(dist[i] / Len) > before)
                {
                    // Exact crossing time so lastLapMs is correct.
                    var over = (dist[i] - Math.Floor(dist[i] / Len) * Len) / speed;
                    var cross = t + dt - over;
                    lastLap[i] = (long)Math.Round((cross - lapStart[i]) * 1000);
                    lapStart[i] = cross;
                }
            }
        }
    }

    [Fact]
    public void Mini_sectors_are_timed_to_the_millisecond_and_coloured()
    {
        var tracker = new LapTracker();
        // Player: 50 m/s on lap 1, 55 m/s on lap 2. Rival: always 40 m/s.
        Drive(tracker, [[50, 55], [40]], 50 + 30);

        var lap1 = tracker.LastMinis;
        // Lap 1 mini sector 0 wasn't observed from its start; the rest are 100 m / 50 m/s.
        Assert.Null(lap1[0]);
        for (var k = 1; k < LapTracker.MiniSectors; k++)
        {
            Assert.InRange(lap1[k]!.Value.Ms, 1998, 2002);
            Assert.Equal(MiniColour.FastestOverall, lap1[k]!.Value.Colour);
        }
        // Lap 2 in progress at 55 m/s: faster than everything → purple, timed from the line.
        var done = tracker.Minis.Where(m => m is not null).ToList();
        Assert.True(done.Count > 5);
        // The test model drives the step that crosses the line at the old speed (≤3 ms off).
        Assert.InRange(tracker.Minis[0]!.Value.Ms, 100000 / 55.0 - 5, 100000 / 55.0 + 5);
        Assert.All(done, m => Assert.Equal(MiniColour.FastestOverall, m!.Value.Colour));
    }

    [Fact]
    public void Slower_lap_shows_yellow_and_a_pb_that_is_not_overall_shows_green()
    {
        var tracker = new LapTracker();
        // Rival sets 55 m/s from lap 1; player does 50 then 45 then 52.
        Drive(tracker, [[50, 45, 52], [55]], 50 + 2500 / 45.0 + 30);

        // Mini 0 had no lap-1 time (not seen from its start), so it is a first PB; skip it.
        var slow = tracker.LastMinis.Skip(1).Where(m => m is not null).ToList();
        Assert.True(slow.Count > 20);
        Assert.All(slow, m => Assert.Equal(MiniColour.SlowerThanBest, m!.Value.Colour));
        var pb = tracker.Minis.Where(m => m is not null).ToList();
        Assert.True(pb.Count > 5);
        Assert.All(pb, m => Assert.Equal(MiniColour.PersonalBest, m!.Value.Colour));
    }

    // --- pit lane / out-lap scenario -------------------------------------------

    /// <summary>Player-only session on a straight "track" along x, so position = lap distance.</summary>
    private sealed class PitDriver(LapTracker tracker)
    {
        private double _fuel = 50, _wear;

        public void Frame(int lap, double d, double t, int driverStatus = 1, int pitStatus = 0, long lastLapMs = 0, double offsetZ = 0)
        {
            var car = new CarRow
            {
                Idx = 0, IsPlayer = true, Lap = lap, LapDistance = d, CurrentLapMs = t,
                DriverStatus = driverStatus, PitStatus = pitStatus, LastLapMs = lastLapMs,
                X = d, Z = offsetZ,
                Speed = 180, Throttle = 1, Brake = 0, Gear = 7,
                // Battery drains 1 kJ per metre in the first half of each lap (Boost there), charges in the second half.
                ErsStoreJ = 3e6 - Math.Min(d, Len / 2) * 1000 + Math.Max(0, d - Len / 2) * 1000,
                ErsDeployMode = d < Len / 2 ? 3 : 1,
                FuelKg = _fuel, TyreWearAvg = _wear, Compound = 16, TyreAge = 3,
            };
            _fuel -= 0.001;
            _wear += 0.0005;
            tracker.Update(LapTrackerTests.Frame("pits", [car], sector2: 1000, sector3: 2000));
        }
    }

    /// <summary>Garage → pit lane → out-lap → line crossed with a timer reset (same lap number) → flying laps → in-lap.</summary>
    private static LapTracker PitScenario(int flyingLaps = 2)
    {
        var tracker = new LapTracker();
        var car = new PitDriver(tracker);
        double t = 0;
        // Garage: 3 s parked 60 m off the track.
        for (var i = 0; i < 90; i++) car.Frame(1, Len - 400, t += FrameMs, driverStatus: 0, pitStatus: 2, offsetZ: 60);
        // Pit lane (flagged) then the pit-exit road (not flagged), 30 m off the track.
        for (var d = Len - 400; d < Len - 100; d += 22.0 / 30) car.Frame(1, d, t += FrameMs, driverStatus: 3, pitStatus: 1, offsetZ: 30);
        for (var d = Len - 100; d < Len; d += 30.0 / 30) car.Frame(1, d, t += FrameMs, driverStatus: 3, offsetZ: 30 * (Len - d) / 100);

        // Cross the line: timer resets, lap number unchanged, status still "out lap" briefly.
        var lap = 1;
        long lastLapMs = 0;
        for (var n = 0; n < flyingLaps; n++)
        {
            // 50 m/s: frame f is at f × 1.667 m and f × 33.3 ms, so the lap takes exactly 50 s.
            for (var f = 0; f * 50.0 / 30 < Len; f++)
                car.Frame(lap, f * 50.0 / 30, f * FrameMs, driverStatus: f * FrameMs < 500 && n == 0 ? 3 : 1, lastLapMs: lastLapMs);
            lastLapMs = 50_000;
            lap++;
        }

        // In-lap into the pit entry road (not flagged yet), 25 m off the track.
        t = 0;
        for (double d = 0; d < Len - 300; d += 50.0 / 30) car.Frame(lap, d, t += FrameMs, driverStatus: 2, lastLapMs: lastLapMs);
        for (var d = Len - 300; d < Len - 50; d += 25.0 / 30) car.Frame(lap, d, t += FrameMs, driverStatus: 2, lastLapMs: lastLapMs, offsetZ: 25);
        return tracker;
    }

    /// <summary>
    /// Qualifying as the game sends it: the lap timer stays at zero in the garage and on the
    /// out-lap, and the lap number only goes up at the end of a flying lap. Garage → out-lap →
    /// flying lap → in-lap → garage → out-lap → flying lap → part of an in-lap.
    /// </summary>
    private static LapTracker QualifyingRuns()
    {
        var tracker = new LapTracker();
        var car = new PitDriver(tracker);
        void Garage(int lap, double d)
        {
            for (var i = 0; i < 120; i++) car.Frame(lap, d, 0, driverStatus: 0, pitStatus: 2, offsetZ: 60);
        }
        void OutLap(int lap, double from)
        {
            for (var d = from; d < Len; d += 40.0 / 30) car.Frame(lap, d, 0, driverStatus: 3, pitStatus: d < 300 ? 1 : 0);
        }
        void Flying(int lap, double speed, long lastLapMs)
        {
            for (var f = 0; f * speed / 30 < Len; f++) car.Frame(lap, f * speed / 30, f * FrameMs, driverStatus: 1, lastLapMs: lastLapMs);
        }
        void InLap(int lap, double to, long lastLapMs)
        {
            for (var f = 0; f * 40.0 / 30 < to; f++)
                car.Frame(lap, f * 40.0 / 30, f * FrameMs, driverStatus: 2, pitStatus: f * 40.0 / 30 > Len - 300 ? 1 : 0, lastLapMs: lastLapMs);
        }

        Garage(1, 20);
        OutLap(1, 20);
        Flying(1, 50, 0);
        InLap(2, Len, 50_000);
        // Over the line in the pit lane: the timer restarts, the lap number stays.
        for (var f = 1; f < 30; f++) car.Frame(2, f * 20.0 / 30, f * FrameMs, driverStatus: 2, pitStatus: 1, lastLapMs: 50_000);
        Garage(2, 20);
        OutLap(2, 20);
        Flying(2, 52, 50_000);
        InLap(3, 800, 48_077);
        return tracker;
    }

    [Fact]
    public void Qualifying_runs_through_the_garage_are_split_into_their_laps()
    {
        var laps = QualifyingRuns().Laps;

        Assert.Equal([LapKind.Out, LapKind.Timed, LapKind.In, LapKind.Out, LapKind.Timed], laps.Select(l => l.Kind));
        Assert.Equal([1, 1, 2, 2, 2], laps.Select(l => l.Number));
        Assert.All(laps, l => Assert.False(l.Stats.Flashback));
        // Both flying laps timed in full: sectors and every mini sector.
        foreach (var (lap, speed) in new[] { (laps[1], 50.0), (laps[4], 52.0) })
        {
            Assert.InRange(lap.TimeMs, 2500 / speed * 1000 - 40, 2500 / speed * 1000 + 40);
            Assert.All(lap.Sectors, s => Assert.NotNull(s));
            Assert.Equal(LapTracker.MiniSectors, lap.Minis.Count(m => m is not null));
            Assert.True(lap.Samples[0].D < 5, "starts at the line");
        }
        // The second flying lap carries nothing over from the pit lane.
        Assert.True(laps[4].Samples[0].T < 100);
        Assert.Equal(laps[4].Id, QualifyingRuns().PlayerBestLap?.Id);
    }

    [Fact]
    public void A_standing_start_behind_the_first_sector_takes_the_games_sector_times()
    {
        var tracker = new LapTracker();
        // On the grid 130 m past the line; the timer starts at the lights. 50 m/s; sectors at 1000 m and 2000 m.
        var t = 0.0;
        for (var d = 130.0; d < Len; d += 50.0 / 30, t += FrameMs)
        {
            var sector = d < 1000 ? 0 : d < 2000 ? 1 : 2;
            tracker.Update(Frame("start", [new CarRow
            {
                Idx = 0, IsPlayer = true, Lap = 1, LapDistance = d, CurrentLapMs = t, DriverStatus = 4, Sector = sector,
                Sector1Ms = sector >= 1 ? 17_400 : 0, Sector2Ms = sector >= 2 ? 20_000 : 0,
            }], sector2: 1000, sector3: 2000));
        }
        tracker.Update(Frame("start", [new CarRow { Idx = 0, IsPlayer = true, Lap = 2, LapDistance = 1, CurrentLapMs = 20, LastLapMs = 47_400, DriverStatus = 4 }],
            sector2: 1000, sector3: 2000));

        var lap = Assert.Single(tracker.Laps);
        Assert.Equal(LapKind.Partial, lap.Kind);
        Assert.Equal(17_400, lap.Sectors[0]);
        Assert.InRange(lap.Sectors[1]!.Value, 19_990, 20_010);
        Assert.InRange(lap.Sectors[2]!.Value, 9_990, 10_010);
        Assert.NotNull(lap.Stats.AvgSpeed);
    }

    [Fact]
    public void First_flying_lap_after_an_out_lap_is_fully_timed_even_when_the_lap_number_does_not_change_at_the_line()
    {
        var best = PitScenario().PlayerBestLap;

        Assert.NotNull(best);
        Assert.Equal(1, best.Number);
        Assert.InRange(best.TimeMs, 49_950, 50_050);
        Assert.Equal(LapTracker.MiniSectors, best.Minis.Count(m => m is not null));
        Assert.All(best.Minis, m =>
        {
            Assert.InRange(m!.Value.Ms, 1995, 2005);
            Assert.Equal(MiniColour.FastestOverall, m.Value.Colour);
        });
    }

    [Fact]
    public void Out_lap_and_in_lap_mini_sectors_are_not_counted()
    {
        var tracker = PitScenario();

        var inLap = tracker.Minis.Where(m => m is not null).ToList();
        Assert.True(inLap.Count > 5);
        Assert.All(inLap, m => Assert.Equal(MiniColour.NotCounted, m!.Value.Colour));
        // The out-lap's pit exit road must not have set a (slow) best: the flying lap was purple everywhere.
        Assert.All(tracker.PlayerBestLap!.Minis, m => Assert.Equal(MiniColour.FastestOverall, m!.Value.Colour));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(1)] // only one flying lap before pitting: the pit entry road still cannot bend the map
    public void Track_map_survives_the_garage_pit_lane_and_pit_entry_road(int flyingLaps)
    {
        var tracker = PitScenario(flyingLaps);

        var offTrack = tracker.Outline.Count(p => p is not null && Math.Abs(p.Z) > 5);
        Assert.Equal(0, offTrack);
        if (flyingLaps == 2) Assert.True(tracker.OutlineFilled > LapTracker.OutlineBins * 0.95);
    }

    [Fact]
    public void Every_lap_is_archived_with_its_kind_sectors_and_stats()
    {
        var tracker = PitScenario();

        Assert.Equal([LapKind.Out, LapKind.Timed, LapKind.Timed], tracker.Laps.Select(l => l.Kind));
        var fly1 = tracker.Laps[1];
        var fly2 = tracker.Laps[2];
        Assert.NotEqual(fly1.Id, fly2.Id);
        // 50 m/s with sectors at 1000 m and 2000 m → 20 s, 20 s, 10 s.
        foreach (var lap in new[] { fly1, fly2 })
        {
            Assert.Equal(50_000, lap.TimeMs);
            Assert.InRange(lap.Sectors[0]!.Value, 19_960, 20_040);
            Assert.InRange(lap.Sectors[1]!.Value, 19_960, 20_040);
            Assert.InRange(lap.Sectors[2]!.Value, 9_960, 10_040);
            Assert.InRange(lap.Stats.BoostPct, 49, 51);
            Assert.InRange(lap.Stats.DeployedJ, 1.23e6, 1.27e6);
            Assert.InRange(lap.Stats.HarvestedJ, 1.23e6, 1.27e6);
            Assert.InRange(lap.Stats.AvgSpeed!.Value, 179.5, 180.5);
            Assert.InRange(lap.Stats.FuelUsedKg!.Value, 1, 2);
            Assert.InRange(lap.Stats.FuelStartKg!.Value, 40, 50);
            Assert.True(lap.Samples.Count < 700, "trace is trimmed for history");
        }
    }

    [Fact]
    public void Other_drivers_fastest_laps_are_recorded_with_the_same_data()
    {
        var tracker = new LapTracker();
        // Player 50 m/s then 55 m/s; rival 48 m/s then 52 m/s, both seen from the line.
        Drive(tracker, [[50, 55], [48, 52]], 2500 / 48.0 + 2500 / 52.0 + 5);

        var rival = Assert.Single(tracker.DriverBests());
        Assert.Equal(1, rival.CarIdx);
        Assert.Equal(2, rival.Number); // the faster of two timed laps
        Assert.InRange(rival.TimeMs, 2500 / 52.0 * 1000 - 40, 2500 / 52.0 * 1000 + 40);
        Assert.True(rival.Samples.Count > 100);
        Assert.Equal(LapTracker.MiniSectors, rival.Minis.Count(m => m is not null));
        Assert.All(tracker.Laps, l => Assert.Equal(0, l.CarIdx));
    }

    [Fact]
    public void Laps_note_the_safety_car_and_the_warnings_given_on_them()
    {
        var tracker = new LapTracker();
        var warnings = 0;
        // Three laps at 50 m/s from the line. Lap 2: VSC from 1000 m, two track-limit warnings.
        for (var lap = 1; lap <= 3; lap++)
        {
            for (var f = 0; f * 50.0 / 30 < Len; f++)
            {
                var d = f * 50.0 / 30;
                if (lap == 2 && f is 300 or 900) warnings++;
                var car = new CarRow
                {
                    Idx = 0, IsPlayer = true, Lap = lap, LapDistance = d, CurrentLapMs = f * FrameMs, DriverStatus = 1,
                    LastLapMs = lap > 1 ? 50_000 : 0, TotalWarnings = warnings, CornerCuttingWarnings = warnings,
                    FiaFlag = lap == 3 && d is > 500 and < 700 ? 3 : 0,
                };
                tracker.Update(Frame("sc", [car], safetyCar: lap == 2 && d > 1000 ? 2 : 0));
            }
        }
        tracker.Update(Frame("sc", [new CarRow { Idx = 0, IsPlayer = true, Lap = 4, CurrentLapMs = 10, LastLapMs = 50_000, DriverStatus = 1, TotalWarnings = 2, CornerCuttingWarnings = 2 }]));

        var (lap1, lap2, lap3) = (tracker.Laps[0], tracker.Laps[1], tracker.Laps[2]);
        Assert.Equal((0, 2, 0), (lap1.Stats.SafetyCar, lap2.Stats.SafetyCar, lap3.Stats.SafetyCar));
        Assert.Equal(0, lap1.Stats.Warnings); // seen from the line, with no warning on it
        Assert.Equal((2, 2), (lap2.Stats.Warnings!.Value, lap2.Stats.TrackLimitWarnings!.Value));
        Assert.Equal(0, lap3.Stats.Warnings);
        Assert.All(tracker.Laps, l => Assert.False(l.Stats.Flashback));
        Assert.Equal([false, false, true], tracker.Laps.Select(l => l.Stats.YellowFlag));
        Assert.All(tracker.Laps, l => Assert.False(l.Stats.BlueFlag));
    }

    // --- history and deltas ------------------------------------------------------

    [Fact]
    public void Deltas_replay_into_the_same_state_as_the_history()
    {
        var tracker = new LapTracker();
        var client = new ClientModel();
        var car = new PitDriver(tracker);

        // Drive two laps, applying a delta after every frame like the broadcaster does.
        double t = 0;
        for (var lap = 1; lap <= 3; lap++)
        {
            t = 0;
            for (var f = 0; f * 50.0 / 30 < Len; f++)
            {
                car.Frame(lap, f * 50.0 / 30, t += FrameMs, lastLapMs: lap > 1 ? 50_000 : 0);
                client.Apply(tracker.TakeDelta());
            }
        }
        // A flashback trims the current lap; the delta must say so.
        car.Frame(3, 1000, 20_000);
        client.Apply(tracker.TakeDelta());

        var history = tracker.History();
        Assert.Equal(history.Current, client.Current);
        Assert.Equal(history.Laps.Select(l => l.Id), client.Laps.Select(l => l.Id));
        Assert.Equal(history.Outline.Count(p => p is not null), client.Outline.Count(p => p is not null));
        Assert.True(client.Laps.Count >= 2);
    }

    [Fact]
    public void Laps_in_progress_restarted_after_a_failure_record_on_as_partial()
    {
        var tracker = new LapTracker();
        var car = new PitDriver(tracker);
        long lastLapMs = 0;
        for (var lap = 1; lap <= 4; lap++)
        {
            for (var f = 0; f * 50.0 / 30 < Len; f++)
            {
                car.Frame(lap, f * 50.0 / 30, f * FrameMs, lastLapMs: lastLapMs);
                // Recording failed halfway round lap 2.
                if (lap == 2 && f * 50.0 / 30 is >= 1200 and < 1200 + 50.0 / 30) tracker.RestartLapsInProgress();
            }
            lastLapMs = 50_000;
        }

        // Lap 1 was seen from the line; lap 2 only from halfway; lap 3 in full.
        Assert.Equal([LapKind.Timed, LapKind.Partial, LapKind.Timed], tracker.Laps.Select(l => l.Kind));
        Assert.Equal([1, 2, 3], tracker.Laps.Select(l => l.Number));
        Assert.True(tracker.Laps[1].Samples[0].D >= 1200);
        Assert.NotEmpty(tracker.Current);
    }

    [Fact]
    public void A_new_session_starts_a_new_generation()
    {
        var tracker = new LapTracker();
        Drive(tracker, [[50]], 5);
        var first = tracker.Generation;

        tracker.Update(Frame("other", [new CarRow { Idx = 0, IsPlayer = true, Lap = 1, DriverStatus = 4 }]));

        Assert.Equal(first + 1, tracker.Generation);
        Assert.Empty(tracker.Laps);
        Assert.Equal("other", tracker.SessionUid);
    }

    [Fact]
    public void A_session_the_game_comes_back_to_carries_on_with_its_laps()
    {
        var tracker = new LapTracker();
        Drive(tracker, [[50]], 2 * Len / 50 + 5);
        var before = tracker.Laps.Select(l => l.Id).ToList();
        Assert.NotEmpty(before);

        // A detour to another session id (with laps of its own) and back.
        tracker.Update(Frame("other", [new CarRow { Idx = 0, IsPlayer = true, Lap = 1, DriverStatus = 4 }]));
        Assert.Empty(tracker.Laps);
        Drive(tracker, [[50]], 2 * Len / 50 + 5);

        Assert.Equal("u", tracker.SessionUid);
        // The laps from before the detour are still there, followed by the new ones.
        Assert.Equal(before, tracker.Laps.Take(before.Count).Select(l => l.Id));
        Assert.True(tracker.Laps.Count > before.Count);
        // The detour had no laps of its own, so there is nothing to keep of it.
        Assert.Null(tracker.PreviousSessionUid);
    }

    /// <summary>What the dashboard does with deltas (mirrors frontend/src/laps/lapView.ts).</summary>
    private sealed class ClientModel
    {
        public List<Sample> Current { get; } = [];
        public List<Lap> Laps { get; } = [];
        public OutlinePoint?[] Outline { get; } = new OutlinePoint?[LapTracker.OutlineBins];

        public void Apply(LapDelta delta)
        {
            Assert.True(delta.Current.From <= Current.Count, "a delta never skips samples");
            Current.RemoveRange(delta.Current.From, Current.Count - delta.Current.From);
            Current.AddRange(delta.Current.Samples);
            Laps.RemoveAll(l => delta.RemovedLapIds.Contains(l.Id));
            Laps.AddRange(delta.AddedLaps.Where(a => Laps.All(l => l.Id != a.Id)));
            foreach (var p in delta.Outline) Outline[p.I] = new OutlinePoint(p.X, p.Z);
        }
    }
}
