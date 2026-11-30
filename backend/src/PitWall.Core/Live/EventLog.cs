using System.Globalization;
using PitWall.Telemetry.Packets;
using static PitWall.Telemetry.Packets.EventData;

namespace PitWall.Core.Live;

/// <summary>Where a car was when something happened.</summary>
/// <param name="Lap">The car's current lap.</param>
/// <param name="LapDistance">Metres from the line; negative before the car has crossed it.</param>
public readonly record struct CarPlace(int Lap, double LapDistance);

/// <summary>One event of the session with its details, for the export.</summary>
/// <param name="T">Session time in seconds.</param>
/// <param name="Vehicle">The car the event is about; null for session-wide events.</param>
/// <param name="Other">The second car (overtaken, collided with, penalty against).</param>
/// <param name="Place">Where <paramref name="Vehicle"/> was, or the player for session-wide events.</param>
/// <param name="PlayerPlace">Where the player was.</param>
/// <param name="Value">A number that goes with the event: penalty seconds, speed-trap km/h, fastest lap s,
/// or the session time a flashback went back to.</param>
/// <param name="TrackLimits">For penalties and warnings: whether the infringement was corner cutting or running wide.</param>
public sealed record LoggedEvent(
    double T,
    string Code,
    string Text,
    int? Vehicle = null,
    int? Other = null,
    CarPlace? Place = null,
    CarPlace? PlayerPlace = null,
    string? Kind = null,
    string? Reason = null,
    double? Value = null,
    int? Lap = null,
    int? PlacesGained = null,
    bool? TrackLimits = null);

/// <summary>
/// Every event of the session in order, with the details the live feed leaves out.
/// Button presses are skipped; they arrive many times a second.
/// </summary>
public sealed class EventLog
{
    /// <summary>A long race with every speed-trap pass stays well below this.</summary>
    public const int MaxEvents = 20_000;

    private readonly List<LoggedEvent> _events = [];

    public IReadOnlyList<LoggedEvent> Events => _events;

    public void Clear() => _events.Clear();

    /// <param name="placeOf">Where a car is now; null when unknown.</param>
    public void Add(double sessionTime, in EventPacket packet, int playerIdx, Func<int, string> name, Func<int, CarPlace?> placeOf)
    {
        if (_events.Count >= MaxEvents) return;
        var code = packet.Code.ToString();
        if (code == "BUTN") return;
        var d = packet.Details;
        var text = EventFeed.Describe(code, d, name) ?? code;
        var player = placeOf(playerIdx);
        LoggedEvent At(int? vehicle, int? other = null) => new(sessionTime, code, text, vehicle, other,
            vehicle is { } v ? placeOf(v) : player, player);

        _events.Add(code switch
        {
            "FTLP" => At(d.As<FastestLap>().VehicleIdx) with { Value = Math.Round(d.As<FastestLap>().LapTime, 3) },
            "RTMT" => At(d.As<Retirement>().VehicleIdx) with { Reason = RaceControlNames.Name(RaceControlNames.ResultReason, d.As<Retirement>().Reason) },
            "TMPT" or "RCWN" or "DTSV" => At(d.As<Vehicle>().VehicleIdx),
            "PENA" => Penalty(At, d.As<Penalty>()),
            "SPTP" => At(d.As<SpeedTrap>().VehicleIdx) with
            {
                Value = Math.Round(d.As<SpeedTrap>().Speed, 1),
                Kind = d.As<SpeedTrap>().IsOverallFastestInSession ? "fastest overall"
                    : d.As<SpeedTrap>().IsDriverFastestInSession ? "personal fastest" : null,
            },
            "SGSV" => At(d.As<StopGoServed>().VehicleIdx) with { Value = Math.Round(d.As<StopGoServed>().StopTime, 1) },
            "FLBK" => At(null) with { Value = Math.Round(d.As<Flashback>().FlashbackSessionTime, 3) },
            "OVTK" => At(d.As<Overtake>().OvertakingVehicleIdx, d.As<Overtake>().BeingOvertakenVehicleIdx),
            "SCAR" => At(null) with
            {
                Kind = RaceControlNames.Name(RaceControlNames.SafetyCarTypes, d.As<SafetyCar>().SafetyCarType),
                Reason = RaceControlNames.Name(RaceControlNames.SafetyCarPhases, d.As<SafetyCar>().EventType),
            },
            "COLL" => At(d.As<Collision>().Vehicle1Idx, d.As<Collision>().Vehicle2Idx) with
            {
                Kind = RaceControlNames.Name(RaceControlNames.CollisionSeverity, d.As<Collision>().Severity),
            },
            "STLG" => At(null) with { Value = d.As<StartLights>().NumLights },
            "DRSD" => At(null) with { Reason = d.As<DrsDisabled>().Reason.ToString(CultureInfo.InvariantCulture) },
            _ => At(null),
        });
    }

    private static LoggedEvent Penalty(Func<int?, int?, LoggedEvent> at, Penalty p) =>
        at(p.VehicleIdx, p.OtherVehicleIdx < 255 ? p.OtherVehicleIdx : null) with
        {
            Kind = RaceControlNames.Name(RaceControlNames.PenaltyTypes, p.PenaltyType),
            Reason = RaceControlNames.Name(RaceControlNames.Infringements, p.InfringementType),
            Value = p.Time is > 0 and < 255 ? p.Time : null,
            Lap = p.LapNum,
            PlacesGained = p.PlacesGained,
            TrackLimits = RaceControlNames.IsTrackLimits(p.InfringementType),
        };
}
