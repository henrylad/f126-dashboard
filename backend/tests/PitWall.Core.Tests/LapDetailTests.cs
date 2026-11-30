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

        Assert.Equal(95, w.SurfaceAvg[0]);
        Assert.Equal(100, w.SurfaceMax[0]);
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
        Assert.Equal(25, w.LockMax[2]);
        Assert.Equal(10, w.SlipPct[0]);
        Assert.Equal(5, w.KerbPct);
        Assert.Equal(2, w.OffTrackPct);
        Assert.Null(w.RideFrontMin);
    }
}
