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

/// <summary>How one lap took one corner.</summary>
/// <param name="BrakeM">Where the lap first braked (over 10 %) for the corner; null if it only lifted.</param>
/// <param name="BrakePeak">Highest brake pressure, 0..1.</param>
/// <param name="LiftM">Where the lap first came off full throttle (below 90 %) for the corner.</param>
/// <param name="ApexM">The lap's own slowest point in the corner.</param>
/// <param name="ThrottleOnM">Where the lap was back over 90 % throttle after its apex.</param>
/// <param name="ExitKmh">Speed at the corner's exit point (the reference lap's full-throttle point).</param>
/// <param name="CornerMs">Time from the corner's entry to its exit point.</param>
/// <param name="StretchMs">Time over the whole stretch the corner owns; these add up to the lap time.</param>
/// <param name="BalanceEntry">Mean front-minus-rear slip angle, degrees, on entry (to the apex), around the apex (±15 m) and on exit; null without extended motion.</param>
public sealed record CornerMetrics(
    Corner Corner, double? BrakeM, double BrakePeak, double? LiftM, double ApexM, double MinKmh, int ApexGear,
    double? ThrottleOnM, double? ExitKmh, double? CornerMs, double? StretchMs,
    double? BalanceEntry, double? BalanceMid, double? BalanceExit);

public static class CornerMeasure
{
    /// <summary>Lateral G above which a point counts as cornering for the balance figures.</summary>
    private const double CorneringG = 1.0;

    /// <summary>How far before the reference lap's entry to look for a lap's braking and lift point, m.</summary>
    public const double ApproachSearchM = 200;

    /// <summary>Measures one lap through one corner; null when the lap doesn't cover the corner.</summary>
    public static CornerMetrics? Measure(Corner c, IReadOnlyList<TracePoint> lap)
    {
        if (lap.Count < 2 || lap[0].D > c.EntryM || lap[^1].D < c.ExitM) return null;
        IEnumerable<TracePoint> Between(double from, double to) => lap.Where(p => p.D >= from && p.D <= to);

        // Only the approach to this corner: a dab of the brake far up the straight is not its braking point.
        var approach = Between(Math.Max(c.FromM, c.EntryM - ApproachSearchM), c.ApexM + 30).ToList();
        double? brakeM = approach.FirstOrDefault(p => p.Brake > 0.1) is { D: var bd } bp && bp.Brake > 0.1 ? bd : null;
        double? liftM = approach.FirstOrDefault(p => p.Throttle < 0.9) is { D: var ld } lp && lp.Throttle < 0.9 ? ld : null;
        var brakePeak = approach.Count > 0 ? approach.Max(p => p.Brake) : 0;

        var core = Between(Math.Max(c.FromM, c.EntryM - 50), Math.Min(c.ToM, c.ExitM + 50)).ToList();
        if (core.Count == 0) return null;
        var apex = core.MinBy(p => p.Speed);
        double? throttleOn = lap.FirstOrDefault(p => p.D >= apex.D && p.Throttle >= 0.9) is { D: var td } tp && tp.Throttle >= 0.9 ? td : null;

        double? Mean(Func<TracePoint, bool> where)
        {
            var pts = lap.Where(p => where(p) && p.Balance is not null && Math.Abs(p.GLat) > CorneringG).ToList();
            return pts.Count > 0 ? Math.Round(pts.Average(p => p.Balance!.Value), 2) : null;
        }

        return new CornerMetrics(
            c, brakeM is { } b ? Math.Round(b, 1) : null, Math.Round(brakePeak, 2), liftM is { } l ? Math.Round(l, 1) : null,
            Math.Round(apex.D, 1), Math.Round(apex.Speed, 1), apex.Gear, throttleOn is { } t ? Math.Round(t, 1) : null,
            At(lap, c.ExitM, p => p.Speed) is { } exit ? Math.Round(exit, 1) : null,
            Span(lap, c.EntryM, c.ExitM), Span(lap, c.FromM, c.ToM),
            Mean(p => p.D >= c.EntryM && p.D < apex.D), Mean(p => Math.Abs(p.D - apex.D) <= 15), Mean(p => p.D > apex.D && p.D <= c.ExitM));
    }

    /// <summary>Time between two lap distances, ms; null outside the lap.</summary>
    private static double? Span(IReadOnlyList<TracePoint> lap, double from, double to) =>
        At(lap, from, p => p.T) is { } a && At(lap, Math.Min(to, lap[^1].D), p => p.T) is { } b && lap[^1].D >= to - 5
            ? Math.Round(b - a) : null;

    /// <summary>A channel at a lap distance, linearly interpolated; null outside the lap.</summary>
    public static double? At(IReadOnlyList<TracePoint> lap, double d, Func<TracePoint, double> channel)
    {
        if (lap.Count == 0 || d < lap[0].D - 5 || d > lap[^1].D) return null;
        if (d <= lap[0].D) return channel(lap[0]);
        int lo = 0, hi = lap.Count - 1;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) >> 1;
            if (lap[mid].D <= d) lo = mid; else hi = mid;
        }
        TracePoint a = lap[lo], b = lap[hi];
        var f = b.D == a.D ? 0 : (d - a.D) / (b.D - a.D);
        return channel(a) + (channel(b) - channel(a)) * f;
    }
}

/// <summary>One corner over many laps: the best and how consistent the laps were.</summary>
/// <param name="Laps">How many laps covered the corner.</param>
/// <param name="BestStretchMs">The fastest time over the corner's stretch and the lap that set it.</param>
/// <param name="StretchSdMs">Standard deviation of the stretch times: how consistent the corner is.</param>
/// <param name="BrakeSdM">Standard deviation of the braking point, m; null when the laps didn't brake.</param>
public sealed record CornerSummary(
    Corner Corner, int Laps, double? BestStretchMs, int? BestLap, double? MeanStretchMs, double? StretchSdMs,
    double? MeanBrakeM, double? BrakeSdM, double? MeanMinKmh, double? MinKmhSd);

public static class CornerSummaries
{
    /// <param name="laps">Each lap's number and its metrics per corner (in corner order, null where it didn't cover it).</param>
    public static IReadOnlyList<CornerSummary> Of(IReadOnlyList<Corner> corners, IReadOnlyList<(int Lap, IReadOnlyList<CornerMetrics?> Metrics)> laps)
    {
        var result = new List<CornerSummary>(corners.Count);
        for (var k = 0; k < corners.Count; k++)
        {
            var taken = laps.Where(l => l.Metrics[k] is not null).Select(l => (l.Lap, M: l.Metrics[k]!)).ToList();
            var timed = taken.Where(t => t.M.StretchMs is not null).ToList();
            var best = timed.Count > 0 ? timed.MinBy(t => t.M.StretchMs!.Value) : default;
            var brakes = taken.Where(t => t.M.BrakeM is not null).Select(t => t.M.BrakeM!.Value).ToList();
            result.Add(new CornerSummary(
                corners[k], taken.Count,
                timed.Count > 0 ? best.M.StretchMs : null, timed.Count > 0 ? best.Lap : null,
                Mean(timed.Select(t => t.M.StretchMs!.Value).ToList()), Sd(timed.Select(t => t.M.StretchMs!.Value).ToList()),
                Mean(brakes), Sd(brakes),
                Mean(taken.Select(t => t.M.MinKmh).ToList()), Sd(taken.Select(t => t.M.MinKmh).ToList())));
        }
        return result;
    }

    /// <summary>The sum of the best stretch times: the lap you could have done. Null unless every corner has one.</summary>
    public static double? TheoreticalBestMs(IReadOnlyList<CornerSummary> summaries) =>
        summaries.Count > 0 && summaries.All(s => s.BestStretchMs is not null) ? summaries.Sum(s => s.BestStretchMs!.Value) : null;

    private static double? Mean(List<double> v) => v.Count > 0 ? Math.Round(v.Average(), 1) : null;

    /// <summary>Sample standard deviation; null for fewer than two values.</summary>
    private static double? Sd(List<double> v)
    {
        if (v.Count < 2) return null;
        var mean = v.Average();
        return Math.Round(Math.Sqrt(v.Sum(x => (x - mean) * (x - mean)) / (v.Count - 1)), 1);
    }
}
