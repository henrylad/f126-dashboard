using PitWall.Core.Live;
using PitWall.Telemetry;
using PitWall.Telemetry.Packets;

namespace PitWall.Core.Tests;

/// <summary>Aggregator behaviour the simulator does not exercise, driven by hand-built packets.</summary>
public class AggregatorTests
{
    private static PacketHeader Header(PacketId id, uint frame = 1) => new()
    {
        PacketFormat = PacketFormat.Version,
        PacketId = id,
        SessionUid = 7,
        SessionTime = frame / 60f,
        FrameIdentifier = frame,
        OverallFrameIdentifier = frame,
        PlayerCarIndex = 1,
    };

    [Fact]
    public void Lists_the_final_classification_in_finishing_order()
    {
        var state = new TelemetryAggregator(TelemetrySource.Udp, TimeProvider.System);
        var packet = new FinalClassificationPacket { Header = Header(PacketId.FinalClassification), NumCars = 3 };
        packet.Cars[0] = new FinalClassificationData { Position = 2, NumLaps = 30, GridPosition = 1, Points = 18, ResultStatus = 3, ResultReason = 2, BestLapTimeInMs = 90_100, TotalRaceTime = 2750.5 };
        packet.Cars[1] = new FinalClassificationData { Position = 1, NumLaps = 30, GridPosition = 3, Points = 25, NumPitStops = 1, ResultStatus = 3, BestLapTimeInMs = 89_900, NumTyreStints = 2 };
        packet.Cars[1].TyreStintsVisual[0] = 17;
        packet.Cars[1].TyreStintsEndLaps[0] = 14;
        packet.Cars[1].TyreStintsVisual[1] = 18;
        packet.Cars[1].TyreStintsEndLaps[1] = 30;
        packet.Cars[2] = new FinalClassificationData { Position = 3, NumLaps = 12, ResultStatus = 4, ResultReason = 8 };

        state.Ingest(PacketCodec.Encode(packet));
        var rows = state.Classification();

        Assert.Equal([1, 0, 2], rows.Select(r => r.CarIdx));
        Assert.True(rows[0].IsPlayer);
        Assert.Equal((25, 1, 3), (rows[0].Points, rows[0].PitStops, rows[0].Grid));
        Assert.Equal([(14, 17), (30, 18)], rows[0].Stints.Select(s => (s.EndLap!.Value, s.VisualCompound)));
        Assert.Equal(2750.5, rows[1].TotalRaceTimeS);
        Assert.Equal((4, 8), (rows[2].ResultStatus, rows[2].ResultReason));
    }

    [Fact]
    public void Has_no_classification_before_the_session_ends() =>
        Assert.Empty(new TelemetryAggregator(TelemetrySource.Udp, TimeProvider.System).Classification());
}
