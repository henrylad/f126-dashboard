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
            RideFront = 21.04f, SlipAngle = new(1, 1, 3, 3), YawRate = 24.5f, BrakeBias = 56, FuelMix = 2, Flag = 3,
            LatForce = new(4000, 4100, 5200, 5300),
        };

        var lines = FramesCsv.Lines([(Lap(7), [frame, frame with { D = 813 }])]).ToList();

        Assert.Equal(3, lines.Count);
        Assert.Equal(FramesCsv.Header.Length, lines[1].Split(',').Length);
        var row = Row(lines[0], lines[1]);
        Assert.Equal(("L7", "7", "timed"), (row["lap"], row["lap_number"], row["kind"]));
        Assert.Equal(("123.457", "812.25", "15433", "287.5"), (row["session_time_s"], row["distance_m"], row["time_ms"], row["speed_kmh"]));
        Assert.Equal(("3", "850", ""), (row["position"], row["gap_ahead_ms"], row["ahead_m"]));
        Assert.Equal(("boost", "true", "false"), (row["ers_mode"], row["overtake"], row["overtake_available"]));
        Assert.Equal(("14.25", "-1"), (row["slip_rl_pct"], row["slip_fl_pct"]));
        Assert.Equal("103", row["tyre_surface_fr_c"]);
        Assert.Equal(("rumble strip", "grass"), (row["surface_rr"], row["surface_fr"]));
        Assert.Equal("21", row["ride_height_front_mm"]);
        Assert.Equal(("2", "24.5", "5300"), (row["balance_deg"], row["yaw_rate_deg_s"], row["lat_force_fr_n"]));
        Assert.Equal(("56", "rich", "yellow"), (row["brake_bias_pct"], row["fuel_mix"], row["flag"]));
    }

    [Fact]
    public void Writes_other_drivers_laps_with_their_name_and_no_extended_motion()
    {
        var frame = new FrameSample { D = 100, T = 1500, Speed = 250, TyreSurface = new(95, 95, 99, 99) };

        var drivers = new DriverLabels(new Dictionary<int, string> { [0] = "NORRIS", [1] = "VERSTAPPEN" }, playerIdx: 1);
        var lines = FramesCsv.Lines([(Lap(5), [frame])], drivers).ToList();

        Assert.StartsWith("driver,lap,", lines[0]);
        var row = Row(lines[0], lines[1]);
        // Labelled like laps.csv and samples.csv, so the files join on the lap column.
        Assert.Equal(("NORRIS", "NOR L5", "99"), (row["driver"], row["lap"], row["tyre_surface_fr_c"]));
        Assert.Equal(("", "", ""), (row["slip_rl_pct"], row["balance_deg"], row["ride_height_front_mm"]));
    }

    [Fact]
    public void Writes_only_the_header_without_frames() =>
        Assert.Single(FramesCsv.Lines([]));
}
