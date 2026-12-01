using System.Text.Json;
using PitWall.Server.Realtime;

namespace PitWall.Server.Tests;

public class FloatPrecisionDoubleConverterTests
{
    private static readonly JsonSerializerOptions Options = new() { Converters = { new FloatPrecisionDoubleConverter() } };

    [Fact]
    public void Writes_floats_with_a_floats_digits_and_other_doubles_in_full()
    {
        double fromFloat = 3059.3206f;
        var json = JsonSerializer.Serialize(new double?[] { fromFloat, 0.1, 300, -2.5, null, double.NaN, double.PositiveInfinity, double.NegativeInfinity }, Options);

        Assert.Equal("[3059.3206,0.1,300,-2.5,null,\"NaN\",\"Infinity\",\"-Infinity\"]", json);
    }

    [Fact]
    public void Reads_back_the_same_float()
    {
        double fromFloat = 0.20000000298023224;
        var back = JsonSerializer.Deserialize<double[]>(JsonSerializer.Serialize(new[] { fromFloat, double.NaN }, Options), Options)!;

        Assert.Equal((float)fromFloat, (float)back[0]);
        Assert.True(double.IsNaN(back[1]));
    }

    [Fact]
    public void Ticks_use_it()
    {
        var json = System.Text.Encoding.UTF8.GetString(ServerMessageJsonContext.Serialize(new TickMessage(
            new PitWall.Core.Live.Snapshot { SessionTime = 49.86666488647461 },
            new PitWall.Core.Laps.LapDelta
            {
                PlayerIdx = 0, PlayerBestLapId = null, Minis = [], LastMinis = [], Current = new(0, []),
                AddedLaps = [], RemovedLapIds = [], DriverBests = [], Outline = [],
            })));

        Assert.Contains("\"sessionTime\":49.866665", json);
    }
}
