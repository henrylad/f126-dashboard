using PitWall.Core.Laps;
using PitWall.Server.Export;

namespace PitWall.Server.Tests;

public class FramesCsvTests
{
    private static Lap Lap(int number) => new()
    {
        Id = number, CarIdx = 0, Number = number, Kind = LapKind.Timed, TimeMs = 90_000,
        Sectors = [null, null, null], Samples = [], Minis = [], Stats = new LapStats(),
    };

    private static Dictionary<string, string> Row(string header, string line) =>
        header.Split(',').Zip(line.Split(',')).ToDictionary(p => p.First, p => p.Second);

    [Fact]
    public void Writes_one_row_per_frame_with_every_wheel()
    {
        var frame = new FrameSample
        {
            SessionTime = 123.4567f, D = 812.25f, T = 15_432.6f, Speed = 287.5f, Throttle = 1, Gear = 7, Rpm = 11_850,
            Pos = 3, GapMs = 850, AheadM = float.NaN, Ers = 2_500_000, ErsMode = 3, Overtake = true,
            Slip = new(14.25f, 3.5f, -1, 0), TyreSurface = new(98, 97, 101, 103), Surface = new(0, 1, 0, 7),
            RideFront = 21.04f,
        };

        var lines = FramesCsv.Lines([(Lap(7), [frame, frame with { D = 813 }])]).ToList();

        Assert.Equal(3, lines.Count);
        Assert.Equal(FramesCsv.Header.Length, lines[1].Split(',').Length);
        var row = Row(lines[0], lines[1]);
        Assert.Equal(("L7", "7", "timed"), (row["lap"], row["lap_number"], row["kind"]));
        Assert.Equal(("123.457", "812.25", "15433", "287.5"), (row["session_time_s"], row["distance_m"], row["time_ms"], row["speed_kmh"]));
        Assert.Equal(("3", "850", ""), (row["position"], row["gap_ahead_ms"], row["ahead_m"]));
        Assert.Equal(("boost", "true"), (row["ers_mode"], row["overtake"]));
        Assert.Equal(("14.25", "-1"), (row["slip_rl_pct"], row["slip_fl_pct"]));
        Assert.Equal("103", row["tyre_surface_fr_c"]);
        Assert.Equal(("rumble strip", "grass"), (row["surface_rr"], row["surface_fr"]));
        Assert.Equal("21", row["ride_height_front_mm"]);
    }

    [Fact]
    public void Writes_only_the_header_without_frames() =>
        Assert.Single(FramesCsv.Lines([]));
}
