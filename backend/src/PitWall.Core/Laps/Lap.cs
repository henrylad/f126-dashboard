using System.Text.Json.Serialization;

namespace PitWall.Core.Laps;

/// <summary>One telemetry point along a lap.</summary>
/// <param name="D">Lap distance, metres.</param>
/// <param name="T">Lap time, ms.</param>
/// <param name="Ers">ERS store, J.</param>
/// <param name="Mode">ERS deploy mode (3 = Boost).</param>
/// <param name="Steer">−1 full left … +1 full right.</param>
/// <param name="SlipFront">Mean wheel slip ratio of the front axle in %; only the player's car has it.</param>
/// <param name="SlipRear">Same for the rear axle.</param>
/// <param name="Pos">Race position; 0 on laps recorded before positions were kept.</param>
/// <param name="GapMs">Race interval to the car one position ahead, ms (0 for the leader).</param>
/// <param name="AheadM">Metres to the nearest car physically ahead on track; null when none or in the pits.</param>
/// <param name="Ot">
/// 2026 overtake mode for this lap (the game's "overtake active"): earned at the detection
/// point within 1 s of the car ahead and kept for the lap; always on in qualifying.
/// </param>
/// <param name="Aero">Active aero: 0 corner mode, 1 straight mode.</param>
/// <param name="X">World position in metres (Y is up); all zero on laps recorded before positions were kept.</param>
public readonly record struct Sample(
    double D, double T, double Speed, double Throttle, double Brake, int Gear, double Ers, int Mode,
    double Steer = 0, int Rpm = 0, double GLat = 0, double GLon = 0, double? SlipFront = null, double? SlipRear = null,
    int Pos = 0, int GapMs = 0, double? AheadM = null,
    double X = 0, double Y = 0, double Z = 0,
    bool Ot = false, int Aero = 0);

public enum MiniColour
{
    /// <summary>Out/in-lap, pits or invalid lap.</summary>
    NotCounted = 0,
    SlowerThanBest = 1,
    PersonalBest = 2,
    FastestOverall = 3,
}

public readonly record struct MiniSector(double Ms, MiniColour Colour);

/// <summary><see cref="Timed"/> = clean lap from line to line; the rest are shown but never used as a reference.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LapKind>))]
public enum LapKind
{
    [JsonStringEnumMemberName("timed")] Timed,
    [JsonStringEnumMemberName("invalid")] Invalid,
    [JsonStringEnumMemberName("out")] Out,
    [JsonStringEnumMemberName("in")] In,
    [JsonStringEnumMemberName("pit")] Pit,
    [JsonStringEnumMemberName("partial")] Partial,
}

public sealed record LapStats
{
    public double TopSpeed { get; init; }
    public double? AvgSpeed { get; init; }
    public double FullThrottlePct { get; init; }
    public double BrakingPct { get; init; }
    public double DeployedJ { get; init; }
    public double HarvestedJ { get; init; }
    public double BoostPct { get; init; }
    public double ErsStartJ { get; init; }
    public double ErsEndJ { get; init; }
    public double? FuelUsedKg { get; init; }
    /// <summary>Fuel in the tank when the lap started, kg; null when the lap start wasn't seen.</summary>
    public double? FuelStartKg { get; init; }
    public double? WearDeltaPct { get; init; }
    public int Compound { get; init; }
    public int TyreAge { get; init; }
    public int GearChanges { get; init; }
    /// <summary>
    /// This lap's speed-trap speed, km/h. The game only reports each car's fastest pass,
    /// so it is known only on laps that set a new fastest pass for the car.
    /// </summary>
    public double? SpeedTrapKmh { get; init; }
    /// <summary>Race position at the first and last sample; null on laps recorded without positions.</summary>
    public int? PosStart { get; init; }
    public int? PosEnd { get; init; }
    /// <summary>Closest time gap to a car ahead on track during the lap, s; null when no car was ahead.</summary>
    public double? AheadMinS { get; init; }
    /// <summary>
    /// Share of the lap driven within <see cref="LapSummary.TrafficGapS"/> of a car ahead on track
    /// (slipstream or dirty air), %; null on laps recorded without gaps.
    /// </summary>
    public double? TrafficPct { get; init; }
    /// <summary>Safety car during the lap: 0 none, 1 Safety Car, 2 Virtual Safety Car, 3 formation lap.</summary>
    public int SafetyCar { get; init; }
    /// <summary>Warnings given during the lap, all kinds and track limits; null when the lap start was not seen.</summary>
    public int? Warnings { get; init; }
    public int? TrackLimitWarnings { get; init; }
    /// <summary>A flashback rewound into this lap.</summary>
    public bool Flashback { get; init; }
    /// <summary>A yellow flag was shown to the car during the lap (danger ahead: lift, no overtaking).</summary>
    public bool YellowFlag { get; init; }
    /// <summary>A blue flag was shown to the car during the lap (a faster car is lapping it).</summary>
    public bool BlueFlag { get; init; }
    /// <summary>
    /// Per wheel (RL, RR, FL, FR): tyre wear added during the lap and at its end, %, and
    /// tyre damage and blistering at its end, %. Null when the game sent no damage data.
    /// </summary>
    public IReadOnlyList<double>? WearAddedPct { get; init; }
    public IReadOnlyList<double>? WearEndPct { get; init; }
    public IReadOnlyList<int>? TyreDamageEnd { get; init; }
    public IReadOnlyList<int>? BlistersEnd { get; init; }
}

/// <summary>A completed lap with its sectors, stats and a trimmed telemetry trace.</summary>
public sealed record Lap
{
    /// <summary>Unique in the session (lap numbers can repeat after the pits).</summary>
    public required int Id { get; init; }
    public required int CarIdx { get; init; }
    /// <summary>Lap number as the game counts it.</summary>
    [JsonPropertyName("lap")]
    public required int Number { get; init; }
    public required LapKind Kind { get; init; }
    public required double TimeMs { get; init; }
    /// <summary>Always three entries; null where the sector was not observed.</summary>
    public required IReadOnlyList<double?> Sectors { get; init; }
    public required IReadOnlyList<Sample> Samples { get; init; }
    public required IReadOnlyList<MiniSector?> Minis { get; init; }
    public required LapStats Stats { get; init; }
    /// <summary>Set on laps loaded from an earlier session; null for this session's laps.</summary>
    public SavedLapInfo? Saved { get; init; }
    /// <summary>The player's car setup at the end of the lap; null for other cars or before the game sent one.</summary>
    public Live.SetupInfo? Setup { get; init; }
    /// <summary>Per-wheel summary from the full-rate frames; your laps recorded by frame only.</summary>
    public LapWheelStats? Wheels { get; init; }
    /// <summary>Energy deployed, harvested and coasted per mini sector; your laps recorded by frame only.</summary>
    public IReadOnlyList<EnergySegment>? Energy { get; init; }
    /// <summary>Every lift-and-coast stretch; your laps recorded by frame only.</summary>
    public IReadOnlyList<CoastZone>? Coasts { get; init; }
    /// <summary>Where Boost was switched on and off and overtake mode earned and lost; laps recorded by frame only.</summary>
    public IReadOnlyList<ErsAction>? ErsActions { get; init; }
    /// <summary>Settings you changed and flags you were shown during the lap; your laps recorded by frame only.</summary>
    public IReadOnlyList<LapChange>? Changes { get; init; }
}

/// <summary>Where a lap from an earlier session came from.</summary>
public sealed record SavedLapInfo(DateTimeOffset SavedAt, int SessionType);
