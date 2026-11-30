using PitWall.Core.Live;
using PitWall.Telemetry.Packets;
using static PitWall.Telemetry.Packets.EventData;

namespace PitWall.Core.Tests;

public class EventFeedTests
{
    private static string Name(int idx) => idx == 3 ? "NORRIS" : $"Car {idx + 1}";

    private static IReadOnlyList<FeedEvent> Feed<T>(string code, T details) where T : unmanaged
    {
        var feed = new EventFeed();
        feed.Add(12.5, new EventPacket { Code = EventCode.From(code), Details = EventDetails.From(details) }, Name);
        return feed.Events;
    }

    [Fact]
    public void Names_the_infringement_of_a_time_penalty() =>
        Assert.Equal("Penalty — NORRIS +5s (Corner cutting gained time)",
            Feed("PENA", new Penalty { PenaltyType = 4, InfringementType = 7, VehicleIdx = 3, Time = 5 })[0].Text);

    [Fact]
    public void Shows_track_limit_warnings_as_warnings() =>
        Assert.Equal("Warning — NORRIS: Corner cutting ran wide gained time (minor)",
            Feed("PENA", new Penalty { PenaltyType = 5, InfringementType = 27, VehicleIdx = 3, Time = 255 })[0].Text);

    [Fact]
    public void Names_the_virtual_safety_car() =>
        Assert.Equal("Virtual Safety Car deployed", Feed("SCAR", new SafetyCar { SafetyCarType = 2, EventType = 0 })[0].Text);
}
