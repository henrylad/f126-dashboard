namespace PitWall.Core.Laps;

/// <summary>
/// Per-wheel summary of a lap from its full-rate frames (your laps, and other drivers'
/// fastest; slip, ride height and balance need extended motion, which only your car has). Lists are ordered
/// RL, RR, FL, FR like the packets. Averages are weighted by distance.
/// </summary>
public sealed record LapWheelStats
{
    /// <summary>
    /// Tyre surface temperature, °C. Null when the game sent fixed values all lap, as it does
    /// for AI cars (e.g. 90 °C on softs, 100 °C on mediums, 105 °C on hards).
    /// </summary>
    public required IReadOnlyList<double>? SurfaceAvg { get; init; }
    public required IReadOnlyList<double>? SurfaceMax { get; init; }
    /// <summary>Tyre carcass (inner) temperature, °C; null like <see cref="SurfaceAvg"/>.</summary>
    public required IReadOnlyList<double>? InnerAvg { get; init; }
    public required IReadOnlyList<double>? InnerMax { get; init; }
    /// <summary>PSI; null like <see cref="SurfaceAvg"/>.</summary>
    public required IReadOnlyList<double>? PressureAvg { get; init; }
    /// <summary>Brake temperature, °C.</summary>
    public required IReadOnlyList<double> BrakeMax { get; init; }
    /// <summary>
    /// Highest wheelspin and deepest lock, both as positive slip ratios, %, and the share
    /// of the lap with more than 10 % slip either way. Null without extended motion
    /// (other drivers' laps).
    /// </summary>
    public IReadOnlyList<double>? SpinMax { get; init; }
    public IReadOnlyList<double>? LockMax { get; init; }
    public IReadOnlyList<double>? SlipPct { get; init; }
    /// <summary>Lowest ride height, mm; null without extended motion.</summary>
    public double? RideFrontMin { get; init; }
    public double? RideRearMin { get; init; }
    /// <summary>Share of the lap with a wheel on a rumble strip, and with a wheel off the track (grass, gravel, ...), %.</summary>
    public double KerbPct { get; init; }
    public double OffTrackPct { get; init; }

    /// <summary>
    /// Car balance while cornering (over <see cref="LapDetail.CorneringG"/> lateral): the
    /// mean front-minus-rear slip angle, degrees (above zero = understeer), and the
    /// share of cornering spent clearly understeering or oversteering (beyond
    /// <see cref="LapDetail.BalanceClearDeg"/>), %. Null without extended motion.
    /// </summary>
    public double? BalanceDeg { get; init; }
    public double? UndersteerPct { get; init; }
    public double? OversteerPct { get; init; }
    /// <summary>Largest sideslip angle of the car, degrees.</summary>
    public double? SideSlipMaxDeg { get; init; }
}

/// <summary>
/// Energy in one stretch of a lap (one of the 25 mini sectors), from the game's
/// deployed and harvested counters rather than the battery level, so deploying and
/// harvesting in the same stretch do not cancel out.
/// </summary>
/// <param name="CoastM">Distance with neither throttle nor brake above 5 % (lift and coast).</param>
/// <param name="CoastHarvestJ">Energy harvested during that coasting.</param>
public sealed record EnergySegment(
    int Index, double FromM, double ToM, double TimeMs, double DeployedJ, double HarvestedJ,
    double BoostPct, double OvertakePct, double CoastM, double CoastHarvestJ);

/// <summary>One stretch of lift and coast: off the throttle, not yet braking.</summary>
/// <param name="IntoBraking">The coasting ended on the brakes (lift before a braking point), not back on the throttle.</param>
public sealed record CoastZone(double FromM, double ToM, double Ms, double EntryKmh, double ExitKmh, double HarvestedJ, bool IntoBraking);

/// <summary>A change of ERS deployment: Boost or overtake mode switched on or off, or a new deploy mode.</summary>
/// <param name="What">"boost on", "boost off", "overtake earned", "overtake lost" or "mode none/medium/hotlap".</param>
/// <param name="ErsJ">Battery charge at that moment, J.</param>
public sealed record ErsAction(double D, double T, string What, double ErsJ);

/// <summary>A setting you changed or a flag you were shown, during a lap.</summary>
/// <param name="What">"brake bias", "fuel mix", "traction control", "abs", "pit limiter" or "flag".</param>
/// <param name="From">The value before, as text (e.g. "56", "standard", "yellow").</param>
public sealed record LapChange(double D, double T, string What, string From, string To);

/// <summary>Summaries that need your full-rate frames.</summary>
public static class LapDetail
{
    /// <summary>Slip ratio beyond which a wheel counts as spinning or locking, %.</summary>
    public const double SlipLimitPct = 10;

    /// <summary>Slip ratio is divided by the car's speed, so it means nothing below this (a standing start reads 300 %), km/h.</summary>
    public const double SlipMinKmh = 30;

    /// <summary>Lateral G above which the car counts as cornering for the balance figures.</summary>
    public const double CorneringG = 1.0;

    /// <summary>A front-minus-rear slip angle beyond this is a clear understeer or oversteer, degrees.</summary>
    public const double BalanceClearDeg = 1.0;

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
        double[] surfaceMin = [double.MaxValue, double.MaxValue, double.MaxValue, double.MaxValue];
        double[] innerMin = [.. surfaceMin];
        var brakeMax = new double[4];
        var spin = new double[4];
        var lockMax = new double[4];
        var slipDist = new double[4];
        double dist = 0, kerb = 0, offTrack = 0;
        double? rideFront = null, rideRear = null;
        double corneringDist = 0, balanceSum = 0, under = 0, over = 0, sideSlip = 0;
        var hasMotion = false;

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
                surfaceMin[w] = Math.Min(surfaceMin[w], f.TyreSurface[w]);
                innerMin[w] = Math.Min(innerMin[w], f.TyreInner[w]);
                brakeMax[w] = Math.Max(brakeMax[w], f.BrakeTemp[w]);
                if (f.Speed >= SlipMinKmh)
                {
                    spin[w] = Math.Max(spin[w], f.Slip[w]);
                    lockMax[w] = Math.Max(lockMax[w], -f.Slip[w]);
                    if (Math.Abs(f.Slip[w]) > SlipLimitPct) slipDist[w] += ds;
                }
                onKerb |= IsKerb(f.Surface[w]);
                off |= IsOffTrack(f.Surface[w]);
            }
            if (onKerb) kerb += ds;
            if (off) offTrack += ds;
            // Zero means the game sent no extended motion for this frame.
            hasMotion |= f.SlipAngle != default || f.Slip != default;
            sideSlip = Math.Max(sideSlip, Math.Abs(f.SideSlip));
            if (Math.Abs(f.GLat) > CorneringG)
            {
                corneringDist += ds;
                balanceSum += f.Balance * ds;
                if (f.Balance > BalanceClearDeg) under += ds;
                if (f.Balance < -BalanceClearDeg) over += ds;
            }
            if (f.RideFront > 0) rideFront = Math.Min(rideFront ?? double.MaxValue, f.RideFront);
            if (f.RideRear > 0) rideRear = Math.Min(rideRear ?? double.MaxValue, f.RideRear);
        }
        if (dist <= 0) return null;

        double[] Avg(double[] sums) => [.. sums.Select(x => Round(x / dist, 1))];
        double[] Rounded(double[] v) => [.. v.Select(x => Round(x, 1))];
        // Real tyres warm and cool over a lap; the game's stand-in values for AI cars never move.
        var placeholder = Enumerable.Range(0, 4).All(w => surfaceMax[w] - surfaceMin[w] < 0.5 && innerMax[w] - innerMin[w] < 0.5);
        return new LapWheelStats
        {
            SurfaceAvg = placeholder ? null : Avg(surfaceSum),
            SurfaceMax = placeholder ? null : Rounded(surfaceMax),
            InnerAvg = placeholder ? null : Avg(innerSum),
            InnerMax = placeholder ? null : Rounded(innerMax),
            PressureAvg = placeholder ? null : [.. pressureSum.Select(x => Round(x / dist, 2))],
            BrakeMax = Rounded(brakeMax),
            SpinMax = hasMotion ? Rounded(spin) : null,
            LockMax = hasMotion ? Rounded(lockMax) : null,
            SlipPct = hasMotion ? [.. slipDist.Select(x => Round(x / dist * 100, 1))] : null,
            RideFrontMin = rideFront is { } rf ? Round(rf, 1) : null,
            RideRearMin = rideRear is { } rr ? Round(rr, 1) : null,
            KerbPct = Round(kerb / dist * 100, 1),
            OffTrackPct = Round(offTrack / dist * 100, 1),
            BalanceDeg = hasMotion && corneringDist > 0 ? Round(balanceSum / corneringDist, 2) : null,
            UndersteerPct = hasMotion && corneringDist > 0 ? Round(under / corneringDist * 100, 1) : null,
            OversteerPct = hasMotion && corneringDist > 0 ? Round(over / corneringDist * 100, 1) : null,
            SideSlipMaxDeg = hasMotion ? Round(sideSlip, 1) : null,
        };
    }

    /// <summary>Pedal input below which the car counts as coasting.</summary>
    public const double CoastPedal = 0.05;

    /// <summary>Coasting is only counted at speed; below this the car is just slow (pits, spins).</summary>
    public const double CoastMinKmh = 80;

    public static bool IsCoasting(in FrameSample f) => f.Throttle < CoastPedal && f.Brake < CoastPedal && f.Speed >= CoastMinKmh;

    /// <summary>Energy per mini sector; null without frames or a track length.</summary>
    public static IReadOnlyList<EnergySegment>? Energy(IReadOnlyList<FrameSample> frames, double trackLength, int segments = MiniSectorTimer.Count)
    {
        if (frames.Count < 2 || trackLength <= 0) return null;
        var size = trackLength / segments;
        var time = new double[segments];
        var deployed = new double[segments];
        var harvested = new double[segments];
        var dist = new double[segments];
        var boost = new double[segments];
        var overtake = new double[segments];
        var coast = new double[segments];
        var coastHarvest = new double[segments];

        for (var i = 1; i < frames.Count; i++)
        {
            FrameSample p = frames[i - 1], f = frames[i];
            var k = Math.Clamp((int)((p.D + f.D) / 2 / size), 0, segments - 1);
            var ds = f.D - p.D;
            // The counters restart at the line; a drop means a restart, not negative energy.
            var dDeployed = Math.Max(0, f.DeployedLapJ - p.DeployedLapJ);
            var dHarvested = Math.Max(0, f.HarvestedLapJ - p.HarvestedLapJ);
            time[k] += f.T - p.T;
            dist[k] += ds;
            deployed[k] += dDeployed;
            harvested[k] += dHarvested;
            if (f.ErsMode == 3) boost[k] += ds;
            if (f.Overtake) overtake[k] += ds;
            if (IsCoasting(f))
            {
                coast[k] += ds;
                coastHarvest[k] += dHarvested;
            }
        }

        double Pct(double x, int k) => dist[k] > 0 ? Round(x / dist[k] * 100, 1) : 0;
        return [.. Enumerable.Range(0, segments).Select(k => new EnergySegment(
            k + 1, Round(k * size, 1), Round((k + 1) * size, 1), Math.Round(time[k]), Math.Round(deployed[k]), Math.Round(harvested[k]),
            Pct(boost[k], k), Pct(overtake[k], k), Round(coast[k], 1), Math.Round(coastHarvest[k])))];
    }

    /// <summary>Shorter coasting is just the gap between pedals.</summary>
    public const double CoastMinM = 10;

    /// <summary>Every lift-and-coast stretch of at least <see cref="CoastMinM"/>, in lap order.</summary>
    public static IReadOnlyList<CoastZone> Coasts(IReadOnlyList<FrameSample> frames)
    {
        var zones = new List<CoastZone>();
        var start = -1;
        for (var i = 0; i <= frames.Count; i++)
        {
            var coasting = i < frames.Count && IsCoasting(frames[i]);
            if (coasting && start < 0) start = i;
            if (coasting || start < 0) continue;

            FrameSample a = frames[start], b = frames[i - 1];
            if (b.D - a.D >= CoastMinM)
            {
                var into = i < frames.Count && frames[i].Brake >= CoastPedal;
                zones.Add(new CoastZone(Round(a.D, 1), Round(b.D, 1), Math.Round(b.T - a.T), Math.Round(a.Speed), Math.Round(b.Speed),
                    Math.Round(Math.Max(0, b.HarvestedLapJ - a.HarvestedLapJ)), into));
            }
            start = -1;
        }
        return zones;
    }

    private static readonly string[] ModeNames = ["none", "medium", "hotlap", "boost"];

    /// <summary>Every switch of Boost, overtake mode or deploy mode during the lap, to the frame.</summary>
    public static IReadOnlyList<ErsAction> ErsActions(IReadOnlyList<FrameSample> frames)
    {
        var actions = new List<ErsAction>();
        for (var i = 1; i < frames.Count; i++)
        {
            FrameSample p = frames[i - 1], f = frames[i];
            ErsAction At(string what) => new(Round(f.D, 1), Math.Round(f.T), what, Math.Round(f.Ers));
            if (f.ErsMode != p.ErsMode)
            {
                if (f.ErsMode == 3) actions.Add(At("boost on"));
                else if (p.ErsMode == 3) actions.Add(At("boost off"));
                if (f.ErsMode != 3) actions.Add(At($"mode {(f.ErsMode < ModeNames.Length ? ModeNames[f.ErsMode] : f.ErsMode.ToString(System.Globalization.CultureInfo.InvariantCulture))}"));
            }
            // Overtake mode is earned or lost once a lap, at the detection point.
            if (f.Overtake != p.Overtake) actions.Add(At(f.Overtake ? "overtake earned" : "overtake lost"));
        }
        return actions;
    }

    private static readonly string[] FuelMixes = ["lean", "standard", "rich", "max"];
    private static readonly string[] TractionControls = ["off", "medium", "full"];
    private static readonly string[] Flags = ["none", "green", "blue", "yellow"];

    private static string Name(string[] names, int v) =>
        v >= 0 && v < names.Length ? names[v] : v.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Every change of brake bias, fuel mix, traction control, ABS, pit limiter and shown flag during the lap.</summary>
    public static IReadOnlyList<LapChange> Changes(IReadOnlyList<FrameSample> frames)
    {
        var changes = new List<LapChange>();
        for (var i = 1; i < frames.Count; i++)
        {
            FrameSample p = frames[i - 1], f = frames[i];
            void Add(string what, string from, string to) => changes.Add(new LapChange(Round(f.D, 1), Math.Round(f.T), what, from, to));
            string Inv(int v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (f.BrakeBias != p.BrakeBias) Add("brake bias", Inv(p.BrakeBias), Inv(f.BrakeBias));
            if (f.FuelMix != p.FuelMix) Add("fuel mix", Name(FuelMixes, p.FuelMix), Name(FuelMixes, f.FuelMix));
            if (f.TractionControl != p.TractionControl) Add("traction control", Name(TractionControls, p.TractionControl), Name(TractionControls, f.TractionControl));
            if (f.Abs != p.Abs) Add("abs", p.Abs ? "on" : "off", f.Abs ? "on" : "off");
            if (f.PitLimiter != p.PitLimiter) Add("pit limiter", p.PitLimiter ? "on" : "off", f.PitLimiter ? "on" : "off");
            if (f.Flag != p.Flag) Add("flag", Name(Flags, p.Flag), Name(Flags, f.Flag));
        }
        return changes;
    }

    private static double Round(double value, int digits) => Math.Round(value, digits, MidpointRounding.AwayFromZero);
}
