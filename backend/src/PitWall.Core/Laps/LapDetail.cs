namespace PitWall.Core.Laps;

/// <summary>
/// Per-wheel summary of one of your laps, from its full-rate frames. Lists are ordered
/// RL, RR, FL, FR like the packets. Averages are weighted by distance.
/// </summary>
public sealed record LapWheelStats
{
    /// <summary>Tyre surface temperature, °C.</summary>
    public required IReadOnlyList<double> SurfaceAvg { get; init; }
    public required IReadOnlyList<double> SurfaceMax { get; init; }
    /// <summary>Tyre carcass (inner) temperature, °C.</summary>
    public required IReadOnlyList<double> InnerAvg { get; init; }
    public required IReadOnlyList<double> InnerMax { get; init; }
    /// <summary>PSI.</summary>
    public required IReadOnlyList<double> PressureAvg { get; init; }
    /// <summary>Brake temperature, °C.</summary>
    public required IReadOnlyList<double> BrakeMax { get; init; }
    /// <summary>Highest wheelspin and deepest lock, both as positive slip ratios, %.</summary>
    public required IReadOnlyList<double> SpinMax { get; init; }
    public required IReadOnlyList<double> LockMax { get; init; }
    /// <summary>Share of the lap with more than 10 % slip either way, %.</summary>
    public required IReadOnlyList<double> SlipPct { get; init; }
    /// <summary>Lowest ride height, mm; null without extended motion.</summary>
    public double? RideFrontMin { get; init; }
    public double? RideRearMin { get; init; }
    /// <summary>Share of the lap with a wheel on a rumble strip, and with a wheel off the track (grass, gravel, ...), %.</summary>
    public double KerbPct { get; init; }
    public double OffTrackPct { get; init; }
}

/// <summary>Summaries that need your full-rate frames.</summary>
public static class LapDetail
{
    /// <summary>Slip ratio beyond which a wheel counts as spinning or locking, %.</summary>
    public const double SlipLimitPct = 10;

    public static bool IsKerb(float surface) => surface is 1 or 11;

    /// <summary>Rock, gravel, mud, sand, grass and water.</summary>
    public static bool IsOffTrack(float surface) => surface is >= 3 and <= 8;

    public static LapWheelStats? Wheels(IReadOnlyList<FrameSample> frames)
    {
        if (frames.Count < 2) return null;
        var surfaceSum = new double[4];
        var innerSum = new double[4];
        var pressureSum = new double[4];
        var surfaceMax = new double[4];
        var innerMax = new double[4];
        var brakeMax = new double[4];
        var spin = new double[4];
        var lockMax = new double[4];
        var slipDist = new double[4];
        double dist = 0, kerb = 0, offTrack = 0;
        double? rideFront = null, rideRear = null;

        for (var i = 0; i < frames.Count; i++)
        {
            var f = frames[i];
            var ds = i == 0 ? 0 : f.D - frames[i - 1].D;
            dist += ds;
            bool onKerb = false, off = false;
            for (var w = 0; w < 4; w++)
            {
                surfaceSum[w] += f.TyreSurface[w] * ds;
                innerSum[w] += f.TyreInner[w] * ds;
                pressureSum[w] += f.TyrePressure[w] * ds;
                surfaceMax[w] = Math.Max(surfaceMax[w], f.TyreSurface[w]);
                innerMax[w] = Math.Max(innerMax[w], f.TyreInner[w]);
                brakeMax[w] = Math.Max(brakeMax[w], f.BrakeTemp[w]);
                spin[w] = Math.Max(spin[w], f.Slip[w]);
                lockMax[w] = Math.Max(lockMax[w], -f.Slip[w]);
                if (Math.Abs(f.Slip[w]) > SlipLimitPct) slipDist[w] += ds;
                onKerb |= IsKerb(f.Surface[w]);
                off |= IsOffTrack(f.Surface[w]);
            }
            if (onKerb) kerb += ds;
            if (off) offTrack += ds;
            // Zero means the game sent no extended motion for this frame.
            if (f.RideFront > 0) rideFront = Math.Min(rideFront ?? double.MaxValue, f.RideFront);
            if (f.RideRear > 0) rideRear = Math.Min(rideRear ?? double.MaxValue, f.RideRear);
        }
        if (dist <= 0) return null;

        double[] Avg(double[] sums) => [.. sums.Select(x => Round(x / dist, 1))];
        double[] Rounded(double[] v) => [.. v.Select(x => Round(x, 1))];
        return new LapWheelStats
        {
            SurfaceAvg = Avg(surfaceSum),
            SurfaceMax = Rounded(surfaceMax),
            InnerAvg = Avg(innerSum),
            InnerMax = Rounded(innerMax),
            PressureAvg = [.. pressureSum.Select(x => Round(x / dist, 2))],
            BrakeMax = Rounded(brakeMax),
            SpinMax = Rounded(spin),
            LockMax = Rounded(lockMax),
            SlipPct = [.. slipDist.Select(x => Round(x / dist * 100, 1))],
            RideFrontMin = rideFront is { } rf ? Round(rf, 1) : null,
            RideRearMin = rideRear is { } rr ? Round(rr, 1) : null,
            KerbPct = Round(kerb / dist * 100, 1),
            OffTrackPct = Round(offTrack / dist * 100, 1),
        };
    }

    private static double Round(double value, int digits) => Math.Round(value, digits, MidpointRounding.AwayFromZero);
}
