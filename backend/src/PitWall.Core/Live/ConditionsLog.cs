using PitWall.Telemetry.Packets;

namespace PitWall.Core.Live;

/// <summary>The session's conditions from a moment on, until the next entry.</summary>
/// <param name="T">Session time, s.</param>
/// <param name="Weather">0 clear, 1 light cloud, 2 overcast, 3 light rain, 4 heavy rain, 5 storm.</param>
/// <param name="RainPct">Chance of rain now, from the forecast, %.</param>
/// <param name="SafetyCar">0 none, 1 Safety Car, 2 Virtual Safety Car, 3 formation lap.</param>
/// <param name="YellowZones">Marshal zones showing a yellow flag, as lap fractions.</param>
/// <param name="PlayerPlace">Where you were at the change.</param>
public sealed record ConditionSample(
    double T, int Weather, int TrackTemp, int AirTemp, int RainPct, int SafetyCar,
    IReadOnlyList<Zone> YellowZones, CarPlace? PlayerPlace);

/// <summary>How the session's conditions changed: a new entry whenever weather, temperatures, rain, safety car or yellow flags change.</summary>
public sealed class ConditionsLog
{
    public const int MaxSamples = 10_000;

    private readonly List<ConditionSample> _samples = [];

    public IReadOnlyList<ConditionSample> Samples => _samples;

    public void Clear() => _samples.Clear();

    public void Add(double sessionTime, in SessionPacket s, CarPlace? playerPlace)
    {
        var yellow = new List<Zone>();
        var count = Math.Min((int)s.NumMarshalZones, 21);
        for (var z = 0; z < count; z++)
        {
            if (s.MarshalZones[z].ZoneFlag != 3) continue;
            var end = z + 1 < count ? s.MarshalZones[z + 1].ZoneStart : 1f;
            yellow.Add(new Zone(Math.Round(s.MarshalZones[z].ZoneStart, 4), Math.Round(end, 4)));
        }
        var rain = 0;
        for (var k = 0; k < Math.Min((int)s.NumWeatherForecastSamples, 64); k++)
        {
            var f = s.WeatherForecastSamples[k];
            if (f.SessionType == s.SessionType && f.TimeOffset == 0) { rain = f.RainPercentage; break; }
        }

        var next = new ConditionSample(sessionTime, s.Weather, s.TrackTemperature, s.AirTemperature, rain, s.SafetyCarStatus, yellow, playerPlace);
        if (_samples.Count > 0 && Same(_samples[^1], next)) return;
        if (_samples.Count < MaxSamples) _samples.Add(next);
    }

    private static bool Same(ConditionSample a, ConditionSample b) =>
        a.Weather == b.Weather && a.TrackTemp == b.TrackTemp && a.AirTemp == b.AirTemp && a.RainPct == b.RainPct
        && a.SafetyCar == b.SafetyCar && a.YellowZones.SequenceEqual(b.YellowZones);
}
