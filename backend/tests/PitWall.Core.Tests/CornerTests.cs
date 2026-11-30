using PitWall.Core.Laps;

namespace PitWall.Core.Tests;

public class CornerTests
{
    /// <summary>
    /// A 3000 m lap, a point every 5 m: a braking corner (left) with its apex at 800 m,
    /// a kink at 1500 m taken nearly flat, and a lift-only corner (right) at 2400 m.
    /// </summary>
    public static List<TracePoint> Lap(double brakeAt = 650, double minSpeed = 100, double timeScale = 1)
    {
        var points = new List<TracePoint>();
        double t = 0;
        for (var d = 0.0; d <= 3000; d += 5)
        {
            double speed = 300, throttle = 1, brake = 0, steer = 0;
            if (d >= brakeAt && d < 800) { speed = 300 - (300 - minSpeed) * (d - brakeAt) / (800 - brakeAt); throttle = 0; brake = 0.9; steer = -0.1; }
            else if (d >= 800 && d < 900) { speed = minSpeed + (d - 800); throttle = 0.6; steer = -0.3; }
            else if (d >= 900 && d < 1100) speed = Math.Min(300, minSpeed + 100 + (d - 900));
            else if (d >= 1480 && d <= 1520) speed = 292;
            else if (d >= 2300 && d < 2400) { speed = 300 - (d - 2300) * 1.5; throttle = 0.5; steer = 0.2; }
            else if (d >= 2400 && d < 2450) { speed = 150 + (d - 2400) * 3; throttle = 0.8; steer = 0.2; }
            if (points.Count > 0) t += 5 / (speed / 3.6) * 1000 * timeScale;
            points.Add(new TracePoint(d, t, speed, throttle, brake, (int)(speed / 40) + 1, steer, Math.Abs(steer) * 15));
        }
        return points;
    }

    [Fact]
    public void Finds_braking_and_lift_corners_and_ignores_kinks()
    {
        var corners = CornerFinder.Find(Lap(), 3000);

        Assert.Equal(2, corners.Count);
        var (first, second) = (corners[0], corners[1]);
        Assert.Equal((1, 650, 800, 900, "left"), (first.Number, first.EntryM, first.ApexM, first.ExitM, first.Direction));
        Assert.Equal(100, first.MinSpeed);
        Assert.Equal((2300, 2400, 2450, "right"), (second.EntryM, second.ApexM, second.ExitM, second.Direction));
    }

    [Fact]
    public void Splits_the_lap_into_one_stretch_per_corner()
    {
        var corners = CornerFinder.Find(Lap(), 3000);

        Assert.Equal(0, corners[0].FromM);
        Assert.Equal((900 + 2300) / 2.0, corners[0].ToM);
        Assert.Equal(corners[0].ToM, corners[1].FromM);
        Assert.Equal(3000, corners[1].ToM);
    }

    [Fact]
    public void Measures_how_a_lap_took_a_corner()
    {
        var reference = Lap();
        var corner = CornerFinder.Find(reference, 3000)[0];

        var m = CornerMeasure.Measure(corner, Lap(brakeAt: 670, minSpeed: 110))!;

        Assert.Equal((670, 670), (m.BrakeM!.Value, m.LiftM!.Value));
        Assert.Equal(0.9, m.BrakePeak);
        Assert.Equal((800, 110), (m.ApexM, m.MinKmh));
        Assert.Equal(900, m.ThrottleOnM);
        Assert.Equal(210, m.ExitKmh);
        Assert.True(m.CornerMs < CornerMeasure.Measure(corner, reference)!.CornerMs);
        Assert.Null(m.BalanceMid);
    }

    [Fact]
    public void Ignores_a_dab_of_the_brake_far_up_the_straight()
    {
        var corner = CornerFinder.Find(Lap(), 3000)[0];
        var lap = Lap().Select(p => p.D is >= 100 and <= 110 ? p with { Brake = 0.15, Throttle = 0.8 } : p).ToList();

        var m = CornerMeasure.Measure(corner, lap)!;

        Assert.Equal((650, 650), (m.BrakeM!.Value, m.LiftM!.Value));
    }

    [Fact]
    public void Says_when_a_corner_was_only_a_lift()
    {
        var corners = CornerFinder.Find(Lap(), 3000);

        var m = CornerMeasure.Measure(corners[1], Lap())!;

        Assert.Null(m.BrakeM);
        Assert.Equal(2300, m.LiftM);
    }

    [Fact]
    public void Stretch_times_add_up_to_the_lap_time()
    {
        var lap = Lap();
        var corners = CornerFinder.Find(lap, 3000);

        var total = corners.Sum(c => CornerMeasure.Measure(c, lap)!.StretchMs!.Value);

        Assert.InRange(total, lap[^1].T - 2, lap[^1].T + 2);
    }

    [Fact]
    public void Skips_a_lap_that_does_not_cover_the_corner()
    {
        var corner = CornerFinder.Find(Lap(), 3000)[1];

        Assert.Null(CornerMeasure.Measure(corner, [.. Lap().Where(p => p.D < 2000)]));
    }

    [Fact]
    public void Splits_the_balance_into_entry_apex_and_exit()
    {
        // Understeer (2°) into the apex, neutral at it, oversteer (−1.5°) on the way out.
        var lap = Lap().Select(p => p with { Balance = p.D < 800 ? 2 : p.D == 800 ? 0 : -1.5 }).ToList();
        var corner = CornerFinder.Find(lap, 3000)[0];

        var m = CornerMeasure.Measure(corner, lap)!;

        Assert.Equal(2, m.BalanceEntry);
        Assert.InRange(m.BalanceMid!.Value, -0.6, 0.6);
        Assert.Equal(-1.5, m.BalanceExit);
    }

    [Fact]
    public void Summarises_each_corner_over_the_laps()
    {
        var reference = Lap();
        var corners = CornerFinder.Find(reference, 3000);
        // Lap 2 brakes 20 m later and carries more speed; lap 3 is the reference again.
        var laps = new[] { (2, Lap(brakeAt: 670, minSpeed: 110)), (3, reference) }
            .Select(l => (l.Item1, (IReadOnlyList<CornerMetrics?>)[.. corners.Select(c => CornerMeasure.Measure(c, l.Item2))]))
            .ToList();

        var summary = CornerSummaries.Of(corners, laps);

        var first = summary[0];
        Assert.Equal(2, first.Laps);
        Assert.Equal(2, first.BestLap);
        Assert.Equal(660, first.MeanBrakeM);
        Assert.Equal(14.1, first.BrakeSdM);
        Assert.Equal(105, first.MeanMinKmh);
        Assert.Null(summary[1].BrakeSdM); // a lift, nobody braked
        // The theoretical best takes lap 2's first corner and the faster of the two elsewhere.
        var best = CornerSummaries.TheoreticalBestMs(summary)!.Value;
        Assert.Equal(summary.Sum(s => s.BestStretchMs!.Value), best);
        Assert.True(best < reference[^1].T);
    }
}
