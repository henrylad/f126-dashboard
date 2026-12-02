namespace PitWall.Core.Laps;

/// <summary>What is known about a finished lap besides its samples.</summary>
public sealed record LapContext
{
    public required int Id { get; init; }
    public required int CarIdx { get; init; }
    public required int Number { get; init; }
    public required LapKind Kind { get; init; }
    public required double TimeMs { get; init; }
    public required double TrackLength { get; init; }
    public required double Sector2Start { get; init; }
    public required double Sector3Start { get; init; }
    public required IReadOnlyList<MiniSector?> Minis { get; init; }
    /// <summary>The lap ended at the line with the lap number going up, so its time is the game's.</summary>
    public bool Finished { get; init; }
    /// <summary>The game's own sector 1 and 2 times, for when the samples don't cover a sector from its start.</summary>
    public double? GameSector1Ms { get; init; }
    public double? GameSector2Ms { get; init; }
    public double? FuelStartKg { get; init; }
    public double FuelEndKg { get; init; }
    public double? WearStartPct { get; init; }
    public double WearEndPct { get; init; }
    public int Compound { get; init; }
    public int TyreAge { get; init; }
    public double? SpeedTrapKmh { get; init; }
    public int SafetyCar { get; init; }
    public int? Warnings { get; init; }
    public int? TrackLimitWarnings { get; init; }
    public bool Flashback { get; init; }
    public bool YellowFlag { get; init; }
    public bool BlueFlag { get; init; }
    /// <summary>Per-wheel tyre wear at the start and end of the lap, and tyre damage and blistering at its end.</summary>
    public IReadOnlyList<double>? WearStart { get; init; }
    public IReadOnlyList<double>? WearEnd { get; init; }
    public IReadOnlyList<int>? TyreDamageEnd { get; init; }
    public IReadOnlyList<int>? BlistersEnd { get; init; }
}

public static class LapSummary
{
    /// <summary>Archived traces keep a sample every few metres.</summary>
    private const double KeepEveryM = 4;

    /// <summary>Within this time gap to a car ahead a lap counts as in traffic (slipstream or dirty air).</summary>
    public const double TrafficGapS = 1.5;

    /// <summary>Below this speed (km/h) a gap in seconds means nothing: on the grid, in a queue behind the safety car.</summary>
    public const double AheadMinKmh = 50;

    /// <summary>Time to cover the gap to the car ahead at the current speed, s; null when slower than <see cref="AheadMinKmh"/>.</summary>
    public static double? AheadSeconds(Sample s) => s.AheadM is { } m && s.Speed >= AheadMinKmh ? m / (s.Speed / 3.6) : null;

    /// <summary>Linear interpolation of a channel at lap distance <paramref name="d"/>; null outside the samples.</summary>
    public static double? Interpolate(IReadOnlyList<Sample> samples, double d, Func<Sample, double> channel)
    {
        if (samples.Count == 0 || d < samples[0].D || d > samples[^1].D) return null;
        int lo = 0, hi = samples.Count - 1;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) >> 1;
            if (samples[mid].D <= d) lo = mid; else hi = mid;
        }
        Sample a = samples[lo], b = samples[hi];
        var f = b.D == a.D ? 0 : (d - a.D) / (b.D - a.D);
        return channel(a) + (channel(b) - channel(a)) * f;
    }

    public static Lap Summarise(IReadOnlyList<Sample> samples, LapContext ctx)
    {
        var complete = ctx.Finished || ctx.Kind is LapKind.Timed or LapKind.Invalid;
        var s1End = Interpolate(samples, ctx.Sector2Start, s => s.T);
        var s2End = Interpolate(samples, ctx.Sector3Start, s => s.T);
        var fromLine = samples.Count > 0 && samples[0].D < 50;
        // From the samples to the millisecond where they cover the sector, else the game's own
        // time (a standing start behind the line, or a lap joined part way).
        var s1 = fromLine ? s1End : ctx.GameSector1Ms;
        var s2 = s2End - s1End ?? ctx.GameSector2Ms;
        double?[] sectors =
        [
            s1,
            s2,
            complete && ctx.TimeMs > 0 && s1 + s2 is { } s12 && ctx.TimeMs > s12 ? ctx.TimeMs - s12 : null,
        ];

        double dist = 0, fullThrottle = 0, braking = 0, boost = 0, deployed = 0, harvested = 0, top = 0, traffic = 0;
        double? aheadMin = null;
        var gearChanges = 0;
        var hasGaps = samples.Any(s => s.Pos > 0);
        for (var i = 0; i < samples.Count; i++)
        {
            var s = samples[i];
            top = Math.Max(top, s.Speed);
            var ahead = AheadSeconds(s);
            if (ahead is { } a && (aheadMin is null || a < aheadMin)) aheadMin = a;
            if (i == 0) continue;
            var p = samples[i - 1];
            var ds = s.D - p.D;
            dist += ds;
            if (s.Throttle >= 0.98) fullThrottle += ds;
            if (s.Brake > 0.05) braking += ds;
            if (s.Mode == 3) boost += ds;
            var dE = s.Ers - p.Ers;
            if (dE > 0) harvested += dE; else deployed -= dE;
            if (s.Gear != p.Gear) gearChanges++;
            if (ahead < TrafficGapS) traffic += ds;
        }
        double Pct(double x) => dist > 0 ? x / dist * 100 : 0;

        return new Lap
        {
            Id = ctx.Id,
            CarIdx = ctx.CarIdx,
            Number = ctx.Number,
            Kind = ctx.Kind,
            TimeMs = ctx.TimeMs,
            Sectors = sectors,
            Samples = Trim(samples),
            Minis = ctx.Minis,
            Stats = new LapStats
            {
                TopSpeed = top,
                AvgSpeed = complete && ctx.TimeMs > 0 ? ctx.TrackLength / (ctx.TimeMs / 1000) * 3.6 : null,
                FullThrottlePct = Pct(fullThrottle),
                BrakingPct = Pct(braking),
                DeployedJ = deployed,
                HarvestedJ = harvested,
                BoostPct = Pct(boost),
                ErsStartJ = samples.Count > 0 ? samples[0].Ers : 0,
                ErsEndJ = samples.Count > 0 ? samples[^1].Ers : 0,
                FuelUsedKg = ctx.FuelStartKg - ctx.FuelEndKg,
                FuelStartKg = ctx.FuelStartKg is { } fuel ? Round(fuel, 2) : null,
                WearDeltaPct = ctx.WearEndPct - ctx.WearStartPct,
                Compound = ctx.Compound,
                TyreAge = ctx.TyreAge,
                GearChanges = gearChanges,
                SpeedTrapKmh = ctx.SpeedTrapKmh,
                PosStart = hasGaps ? samples[0].Pos : null,
                PosEnd = hasGaps ? samples[^1].Pos : null,
                AheadMinS = aheadMin is { } m ? Round(m, 2) : null,
                TrafficPct = hasGaps ? Round(Pct(traffic), 1) : null,
                SafetyCar = ctx.SafetyCar,
                Warnings = ctx.Warnings,
                TrackLimitWarnings = ctx.TrackLimitWarnings,
                Flashback = ctx.Flashback,
                YellowFlag = ctx.YellowFlag,
                BlueFlag = ctx.BlueFlag,
                WearAddedPct = ctx.WearStart is { Count: 4 } ws && ctx.WearEnd is { Count: 4 } we
                    ? [.. ws.Zip(we, (x, y) => Round(y - x, 2))] : null,
                WearEndPct = ctx.WearEnd is { Count: 4 } e ? [.. e.Select(x => Round(x, 2))] : null,
                TyreDamageEnd = ctx.TyreDamageEnd is { Count: 4 } td ? td : null,
                BlistersEnd = ctx.BlistersEnd is { Count: 4 } bl ? bl : null,
            },
        };
    }

    /// <summary>Keeps a sample every few metres (plus the last) with rounded values, to keep history small.</summary>
    private static List<Sample> Trim(IReadOnlyList<Sample> samples)
    {
        // Sized up front: a kept sample is at least KeepEveryM past the one before, so the
        // list never has to grow (and copy itself) on the way.
        var span = samples.Count > 1 ? samples[^1].D - samples[0].D : 0;
        var result = new List<Sample>((int)Math.Min(samples.Count, Math.Max(0, span) / KeepEveryM + 2));
        for (var i = 0; i < samples.Count; i++)
        {
            var s = samples[i];
            if (result.Count > 0 && s.D - result[^1].D < KeepEveryM && i != samples.Count - 1) continue;
            result.Add(new Sample(
                D: Round(s.D, 1),
                T: Round(s.T),
                Speed: Round(s.Speed),
                Throttle: Round(s.Throttle, 2),
                Brake: Round(s.Brake, 2),
                Gear: s.Gear,
                Ers: Round(s.Ers),
                Mode: s.Mode,
                Steer: Round(s.Steer, 2),
                Rpm: s.Rpm,
                GLat: Round(s.GLat, 2),
                GLon: Round(s.GLon, 2),
                SlipFront: s.SlipFront is { } f ? Round(f, 1) : null,
                SlipRear: s.SlipRear is { } r ? Round(r, 1) : null,
                Pos: s.Pos,
                GapMs: s.GapMs,
                AheadM: s.AheadM is { } a ? Round(a) : null,
                // Centimetres are plenty to compare lines.
                X: Round(s.X, 2),
                Y: Round(s.Y, 2),
                Z: Round(s.Z, 2),
                Ot: s.Ot,
                Aero: s.Aero));
        }
        return result;
    }

    private static double Round(double value, int digits = 0) => Math.Round(value, digits, MidpointRounding.AwayFromZero);
}
