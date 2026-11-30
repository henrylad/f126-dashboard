namespace PitWall.Core.Live;

// The whole field's session as the game reports it (session history and final
// classification). The server exports these; the live dashboard does not use them.

/// <summary>One lap of a car as the game timed it. Sector times are 0 when not set.</summary>
public sealed record HistoryLap(int Lap, int TimeMs, int S1Ms, int S2Ms, int S3Ms, bool Valid, bool S1Valid, bool S2Valid, bool S3Valid);

/// <param name="EndLap">Last lap on this set; null while the stint is still running.</param>
public sealed record TyreStint(int? EndLap, int ActualCompound, int VisualCompound);

/// <summary>Every lap and tyre stint of one car (packet 11).</summary>
/// <param name="BestLap">Lap number of the car's best lap; 0 before it has one.</param>
public sealed record CarHistory(int CarIdx, string Driver, int TeamId, bool IsPlayer, int BestLap,
    IReadOnlyList<HistoryLap> Laps, IReadOnlyList<TyreStint> Stints);

/// <summary>A car's final result (packet 8).</summary>
public sealed record ClassificationRow
{
    public int CarIdx { get; init; }
    public string Driver { get; init; } = "";
    public int TeamId { get; init; }
    public bool IsPlayer { get; init; }
    public int Position { get; init; }
    public int Laps { get; init; }
    public int Grid { get; init; }
    public int Points { get; init; }
    public int PitStops { get; init; }
    public int ResultStatus { get; init; }
    public int ResultReason { get; init; }
    public int BestLapMs { get; init; }
    /// <summary>Seconds, without penalties.</summary>
    public double TotalRaceTimeS { get; init; }
    public int PenaltiesS { get; init; }
    public int Penalties { get; init; }
    public IReadOnlyList<TyreStint> Stints { get; init; } = [];
}
