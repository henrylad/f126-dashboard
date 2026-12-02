using PitWall.Core.Laps;

namespace PitWall.Core.Tests;

public class LapDetailTests
{
    /// <summary>Frames every 10 m over 1000 m.</summary>
    private static List<FrameSample> Frames(Func<float, FrameSample, FrameSample> shape) =>
        [.. Enumerable.Range(0, 101).Select(i => shape(i * 10, new FrameSample { D = i * 10, T = i * 200, Speed = 180, Throttle = 1 }))];

    [Fact]
    public void Averages_temperatures_by_distance_and_finds_the_peaks()
    {
        var frames = Frames((d, f) => f with
        {
            TyreSurface = new(d <= 500 ? 90 : 100, 95, 85, 85),
            BrakeTemp = new(400, 400, d == 300 ? 900 : 500, 500),
        });

        var w = LapDetail.Wheels(frames)!;

        Assert.Equal(95, w.SurfaceAvg![0]);
        Assert.Equal(100, w.SurfaceMax![0]);
        Assert.Equal(900, w.BrakeMax[2]);
    }

    [Fact]
    public void Tells_wheelspin_from_locking_and_counts_kerbs_and_off_track()
    {
        var frames = Frames((d, f) => f with
        {
            // Inner rear spins on exit (200–300 m), front left locks into the corner at 600 m.
            Slip = new(d is > 200 and <= 300 ? 18 : 2, 3, d == 600 ? -25 : 0, 0),
            Surface = new(0, 0, d is > 400 and <= 450 ? 1 : 0, d is > 800 and <= 820 ? 7 : 0),
        });

        var w = LapDetail.Wheels(frames)!;

        Assert.Equal([18, 3, 0, 0], w.SpinMax);
        Assert.Equal(25, w.LockMax![2]);
        Assert.Equal(10, w.SlipPct![0]);
        Assert.Equal(5, w.KerbPct);
        Assert.Equal(2, w.OffTrackPct);
        Assert.Null(w.RideFrontMin);
        Assert.Null(w.BalanceDeg);
    }

    [Fact]
    public void Leaves_slip_empty_without_extended_motion()
    {
        var w = LapDetail.Wheels(Frames((d, f) => f with { TyreSurface = new(d < 500 ? 88 : 92, 90, 95, 95) }))!;

        Assert.Equal(95, w.SurfaceAvg![2]);
        Assert.Null(w.SpinMax);
        Assert.Null(w.LockMax);
        Assert.Null(w.SlipPct);
    }

    [Fact]
    public void Leaves_out_the_fixed_tyre_values_the_game_sends_for_ai_cars()
    {
        var w = LapDetail.Wheels(Frames((_, f) => f with
        {
            TyreSurface = new(100, 100, 100, 100), TyreInner = new(95, 95, 95, 95), TyrePressure = new(21.9f, 21.9f, 23.3f, 23.3f),
            BrakeTemp = new(900, 900, 950, 950),
        }))!;

        Assert.Null(w.SurfaceAvg);
        Assert.Null(w.InnerMax);
        Assert.Null(w.PressureAvg);
        Assert.Equal(950, w.BrakeMax[2]);
    }

    [Fact]
    public void Ignores_wheel_slip_at_walking_pace()
    {
        // A standing start: 287 % slip while the car barely moves, then normal running.
        var w = LapDetail.Wheels(Frames((d, f) => f with { Speed = d < 30 ? 5 : 180, Slip = new(d < 30 ? 287 : 6, 0, 0, 0) }))!;

        Assert.Equal(6, w.SpinMax![0]);
    }

    [Fact]
    public void Measures_the_balance_while_cornering()
    {
        var frames = Frames((d, f) => f with
        {
            // Corner from 200 to 600 m: understeer (front 4°, rear 2°) on entry, oversteer (front 2°, rear 4°) after 500 m.
            GLat = d is > 200 and <= 600 ? 3 : 0,
            SlipAngle = d is > 200 and <= 500 ? new(2, 2, 4, 4) : d is > 500 and <= 600 ? new(-4, -4, -2, -2) : new(0.1f, 0.1f, 0.1f, 0.1f),
            SideSlip = d == 550 ? -6.5f : 0,
        });

        var w = LapDetail.Wheels(frames)!;

        Assert.Equal(1, w.BalanceDeg);       // 300 m at +2°, 100 m at −2°
        Assert.Equal(75, w.UndersteerPct);
        Assert.Equal(25, w.OversteerPct);
        Assert.Equal(6.5, w.SideSlipMaxDeg);
    }

    [Fact]
    public void Splits_deployed_and_harvested_energy_into_mini_sectors()
    {
        // 1000 m in 25 stretches of 40 m. Deploy 1 kJ per metre up to 400 m (Boost),
        // then coast from 400 to 480 m harvesting 2 kJ per metre, then harvest 1 kJ/m under braking.
        var frames = Frames((d, f) => f with
        {
            DeployedLapJ = Math.Min(d, 400) * 1000,
            HarvestedLapJ = d <= 400 ? 0 : d <= 480 ? (d - 400) * 2000 : 160_000 + (d - 480) * 1000,
            ErsMode = (byte)(d <= 400 ? 3 : 1),
            Throttle = d <= 400 ? 1 : 0,
            Brake = d > 480 ? 0.8f : 0,
        });

        var e = LapDetail.Energy(frames, trackLength: 1000)!;

        Assert.Equal(25, e.Count);
        Assert.Equal((1, 0, 40), (e[0].Index, e[0].FromM, e[0].ToM));
        Assert.Equal(40_000, e[0].DeployedJ);
        Assert.Equal(100, e[0].BoostPct);
        Assert.Equal(800, e[0].TimeMs);
        Assert.Equal(400_000, e.Sum(s => s.DeployedJ));
        Assert.Equal(160_000 + 520_000, e.Sum(s => s.HarvestedJ));
        // Coasting: 400–480 m, the 11th and 12th stretches.
        Assert.Equal((40, 80_000), (e[10].CoastM, e[10].CoastHarvestJ));
        Assert.Equal(80, e.Sum(s => s.CoastM));
    }

    [Fact]
    public void Treats_a_counter_reset_as_no_energy()
    {
        var frames = Frames((d, f) => f with { DeployedLapJ = d < 500 ? 300_000 : 0 });

        Assert.Equal(0, LapDetail.Energy(frames, 1000)!.Sum(s => s.DeployedJ));
    }

    [Fact]
    public void Finds_lift_and_coast_before_braking_and_ignores_short_gaps()
    {
        var frames = Frames((d, f) => f with
        {
            // Lift at 300 m, brake from 360 m; a 5 m gap between pedals at 700 m.
            Throttle = d is > 300 and < 400 || d == 700 ? 0 : 1,
            Brake = d is >= 360 and < 400 ? 0.9f : 0,
            Speed = d is > 300 and < 360 ? 300 - (d - 300) / 10 : 300,
            HarvestedLapJ = d > 300 ? (d - 300) * 1000 : 0,
        });

        var zone = Assert.Single(LapDetail.Coasts(frames));

        Assert.Equal((310, 350), (zone.FromM, zone.ToM));
        Assert.Equal((299, 295), (zone.EntryKmh, zone.ExitKmh));
        Assert.Equal(800, zone.Ms);
        Assert.Equal(40_000, zone.HarvestedJ);
        Assert.True(zone.IntoBraking);
    }

    [Fact]
    public void Lists_where_boost_and_overtake_mode_were_switched()
    {
        var frames = Frames((d, f) => f with
        {
            ErsMode = (byte)(d is >= 200 and < 500 ? 3 : 1),
            Overtake = d is >= 250 and < 300,
            Ers = 3e6f - d * 1000,
        });

        var actions = LapDetail.ErsActions(frames);

        Assert.Equal(
            [(200, "boost on"), (250, "overtake earned"), (300, "overtake lost"), (500, "boost off"), (500, "mode medium")],
            actions.Select(a => (a.D, a.What)));
        Assert.Equal(2_800_000, actions[0].ErsJ);
        Assert.Equal(4000, actions[0].T);
    }

    [Fact]
    public void Lists_the_settings_you_changed_and_the_flags_you_saw()
    {
        var frames = Frames((d, f) => f with
        {
            BrakeBias = (byte)(d < 300 ? 56 : 54),
            FuelMix = (byte)(d < 700 ? 1 : 0),
            Flag = (sbyte)(d is >= 400 and < 450 ? 3 : 0),
        });

        var changes = LapDetail.Changes(frames);

        Assert.Equal(
            [(300, "brake bias", "56", "54"), (400, "flag", "none", "yellow"), (450, "flag", "yellow", "none"), (700, "fuel mix", "standard", "lean")],
            changes.Select(c => (c.D, c.What, c.From, c.To)));
        Assert.Equal(6000, changes[0].T);
    }
}
