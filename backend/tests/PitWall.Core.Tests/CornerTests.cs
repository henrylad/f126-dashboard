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
            points.Add(new TracePoint(d, t, speed, throttle, brake, (int)(speed / 40) + 1, steer, Math.Abs(steer) * 10));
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
}
