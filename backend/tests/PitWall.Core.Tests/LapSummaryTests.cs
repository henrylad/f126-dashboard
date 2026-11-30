using PitWall.Core.Laps;

namespace PitWall.Core.Tests;

public class LapSummaryTests
{
    private static LapContext Context(LapKind kind = LapKind.Timed) => new()
    {
        Id = 1, CarIdx = 0, Number = 3, Kind = kind, TimeMs = 100_000, TrackLength = 1000,
        Sector2Start = 300, Sector3Start = 600, Minis = [],
    };

    /// <summary>A sample every 10 m at 180 km/h (50 m/s).</summary>
    private static List<Sample> Lap(Func<double, Sample, Sample> shape) =>
        [.. Enumerable.Range(0, 101).Select(i => shape(i * 10, new Sample(i * 10, i * 200, 180, 1, 0, 6, 3e6, 1)))];

    [Fact]
    public void Measures_traffic_as_the_share_of_the_lap_close_behind_a_car()
    {
        // 25 m behind a car (0.5 s) for the first 400 m, then 200 m (4 s).
        var samples = Lap((d, s) => s with { Pos = d < 500 ? 5 : 4, AheadM = d <= 400 ? 25 : 200 });

        var stats = LapSummary.Summarise(samples, Context()).Stats;

        Assert.Equal(40, stats.TrafficPct);
        Assert.Equal(0.5, stats.AheadMinS);
        Assert.Equal((5, 4), (stats.PosStart!.Value, stats.PosEnd!.Value));
    }

    [Fact]
    public void Leaves_traffic_unknown_on_laps_recorded_without_gaps()
    {
        var stats = LapSummary.Summarise(Lap((_, s) => s), Context()).Stats;

        Assert.Null(stats.TrafficPct);
        Assert.Null(stats.PosStart);
        Assert.Null(stats.AheadMinS);
    }
}
