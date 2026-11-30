namespace PitWall.Core.Laps;

/// <summary>One point of a lap trace, from the 4 m samples or the full-rate frames.</summary>
/// <param name="Balance">Front-minus-rear slip angle, degrees; null without extended motion.</param>
public readonly record struct TracePoint(
    double D, double T, double Speed, double Throttle, double Brake, int Gear, double Steer, double GLat, double? Balance = null)
{
    /// <summary>A lap's trace: its full-rate frames when it has them, otherwise its samples.</summary>
    public static IReadOnlyList<TracePoint> Of(Lap lap, IReadOnlyList<FrameSample>? frames)
    {
        if (frames is { Count: > 1 })
        {
            var motion = frames.Any(f => f.SlipAngle != default);
            return [.. frames.Select(f => new TracePoint(f.D, f.T, f.Speed, f.Throttle, f.Brake, f.Gear, f.Steer, f.GLat, motion ? f.Balance : null))];
        }
        return [.. lap.Samples.Select(s => new TracePoint(s.D, s.T, s.Speed, s.Throttle, s.Brake, s.Gear, s.Steer, s.GLat))];
    }
}

/// <summary>
/// A corner found on the reference lap.
/// </summary>
/// <param name="Number">1-based, in lap order.</param>
/// <param name="EntryM">Where the reference lap starts slowing for it (brake or lift).</param>
/// <param name="ApexM">The reference lap's slowest point in it.</param>
/// <param name="ExitM">Where the reference lap is back at full throttle.</param>
/// <param name="FromM">Start of the stretch of lap the corner owns (half the straight before it).</param>
/// <param name="ToM">End of that stretch (half the straight after it).</param>
/// <param name="Direction">"left" or "right", from the steering at the apex.</param>
public sealed record Corner(int Number, double EntryM, double ApexM, double ExitM, double FromM, double ToM, double MinSpeed, string Direction);

/// <summary>Finds the corners of a track from one lap's speed trace.</summary>
public static class CornerFinder
{
    /// <summary>A slowdown smaller than this is a kink taken nearly flat, not a corner, km/h.</summary>
    public const double MinDropKmh = 15;

    /// <summary>An apex is the slowest point within this distance either side, m.</summary>
    private const double ApexWindowM = 120;

    /// <summary>How far before the apex to look for the top speed of the approach, m.</summary>
    private const double ApproachM = 500;

    /// <summary>Full throttle, for the exit and the end of the approach.</summary>
    private const double FullThrottle = 0.95;

    public static IReadOnlyList<Corner> Find(IReadOnlyList<TracePoint> lap, double trackLength)
    {
        if (lap.Count < 10 || trackLength <= 0) return [];
        var apexes = new List<int>();
        for (var i = 1; i < lap.Count - 1; i++)
        {
            var p = lap[i];
            var isMin = true;
            for (var j = i - 1; j >= 0 && p.D - lap[j].D <= ApexWindowM && isMin; j--) isMin = lap[j].Speed > p.Speed;
            for (var j = i + 1; j < lap.Count && lap[j].D - p.D <= ApexWindowM && isMin; j++) isMin = lap[j].Speed >= p.Speed;
            if (!isMin) continue;
            var approachTop = 0.0;
            for (var j = i - 1; j >= 0 && p.D - lap[j].D <= ApproachM; j--) approachTop = Math.Max(approachTop, lap[j].Speed);
            if (approachTop - p.Speed >= MinDropKmh) apexes.Add(i);
        }

        var corners = new List<(double Entry, double Apex, double Exit, double Speed, double Steer)>();
        foreach (var a in apexes)
        {
            var e = a;
            while (e > 0 && lap[a].D - lap[e - 1].D <= ApproachM
                && (lap[e - 1].Throttle < FullThrottle || lap[e - 1].Brake > 0.05)) e--;
            var x = a;
            while (x < lap.Count - 1 && lap[x].Throttle < FullThrottle) x++;
            var entry = lap[e].D;
            if (corners.Count > 0 && entry < corners[^1].Exit)
            {
                // Back-to-back corners (a chicane): the first ends where the second starts, between their apexes.
                entry = Math.Max(corners[^1].Apex, entry);
                corners[^1] = corners[^1] with { Exit = entry };
            }
            corners.Add((entry, lap[a].D, Math.Max(lap[x].D, lap[a].D), lap[a].Speed, lap[a].Steer));
        }

        var result = new List<Corner>(corners.Count);
        for (var k = 0; k < corners.Count; k++)
        {
            var c = corners[k];
            var from = k == 0 ? 0 : (corners[k - 1].Exit + c.Entry) / 2;
            var to = k == corners.Count - 1 ? trackLength : (c.Exit + corners[k + 1].Entry) / 2;
            result.Add(new Corner(k + 1, Math.Round(c.Entry, 1), Math.Round(c.Apex, 1), Math.Round(c.Exit, 1),
                Math.Round(from, 1), Math.Round(to, 1), Math.Round(c.Speed), c.Steer < 0 ? "left" : "right"));
        }
        return result;
    }
}
