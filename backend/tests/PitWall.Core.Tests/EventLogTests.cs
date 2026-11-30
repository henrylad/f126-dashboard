using PitWall.Core.Live;
using PitWall.Telemetry.Packets;
using static PitWall.Telemetry.Packets.EventData;

namespace PitWall.Core.Tests;

public class EventLogTests
{
    private static readonly Dictionary<int, CarPlace> Places = new() { [0] = new(5, 1200), [3] = new(5, 1180) };

    private static LoggedEvent Log<T>(string code, T details) where T : unmanaged
    {
        var log = new EventLog();
        log.Add(321.5, new EventPacket { Code = EventCode.From(code), Details = EventDetails.From(details) }, playerIdx: 0,
            i => i == 3 ? "NORRIS" : $"Car {i + 1}", i => Places.TryGetValue(i, out var p) ? p : null);
        return Assert.Single(log.Events);
    }

    [Fact]
    public void Keeps_the_penalty_details_and_where_the_car_was()
    {
        var e = Log("PENA", new Penalty { PenaltyType = 5, InfringementType = 7, VehicleIdx = 3, OtherVehicleIdx = 255, Time = 255, LapNum = 5 });

        Assert.Equal((321.5, "PENA", 3), (e.T, e.Code, e.Vehicle!.Value));
        Assert.Null(e.Other);
        Assert.Equal(("Warning", "Corner cutting gained time", 5), (e.Kind, e.Reason, e.Lap!.Value));
        Assert.True(e.TrackLimits);
        Assert.Null(e.Value);
        Assert.Equal(new CarPlace(5, 1180), e.Place);
        Assert.Equal(new CarPlace(5, 1200), e.PlayerPlace);
    }

    [Fact]
    public void Keeps_both_cars_of_an_overtake()
    {
        var e = Log("OVTK", new Overtake { OvertakingVehicleIdx = 0, BeingOvertakenVehicleIdx = 3 });

        Assert.Equal((0, 3), (e.Vehicle!.Value, e.Other!.Value));
        Assert.Equal("Car 1 passes NORRIS", e.Text);
    }

    [Fact]
    public void Keeps_the_time_a_flashback_went_back_to()
    {
        var e = Log("FLBK", new Flashback { FlashbackFrameIdentifier = 900, FlashbackSessionTime = 300.25f });

        Assert.Equal(300.25, e.Value);
        Assert.Null(e.Vehicle);
        Assert.Equal(new CarPlace(5, 1200), e.Place);
    }

    [Fact]
    public void Names_the_safety_car_type_and_phase()
    {
        var e = Log("SCAR", new SafetyCar { SafetyCarType = 2, EventType = 1 });

        Assert.Equal(("Virtual Safety Car", "returning"), (e.Kind, e.Reason));
    }

    [Fact]
    public void Skips_button_presses()
    {
        var log = new EventLog();
        log.Add(1, new EventPacket { Code = EventCode.From("BUTN") }, 0, _ => "", _ => null);

        Assert.Empty(log.Events);
    }
}
