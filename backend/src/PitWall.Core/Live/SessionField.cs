namespace PitWall.Core.Live;

/// <summary>
/// The whole field's session for the export: every car's laps and tyre stints, the
/// final classification and the full event log. Served as JSON; the dashboard turns
/// it into CSV files next to its own.
/// </summary>
public sealed record SessionField(
    string SessionUid,
    IReadOnlyList<CarHistory> History,
    IReadOnlyList<ClassificationRow> Classification,
    IReadOnlyList<LoggedEvent> Events)
{
    /// <summary>Every car's damage as it happened.</summary>
    public IReadOnlyList<DamageEvent> Damage { get; init; } = [];
    /// <summary>Every car's pit stops.</summary>
    public IReadOnlyList<PitStop> PitStops { get; init; } = [];
    /// <summary>Every car's tyre sets for the weekend, as the game last reported them.</summary>
    public IReadOnlyList<CarTyreSets> TyreSets { get; init; } = [];
    /// <summary>How the conditions changed over the session (weather, temperatures, rain, safety car, yellow flags).</summary>
    public IReadOnlyList<ConditionSample> Conditions { get; init; } = [];
    /// <summary>Assists and rules of the session; null before the session packet.</summary>
    public SessionSettings? Settings { get; init; }

    /// <summary>
    /// This session's field followed by more of the same session, recorded after the game
    /// had briefly moved to another session id and back: what each car reported last
    /// wins, and the logs carry on.
    /// </summary>
    public SessionField Then(SessionField later) => new(SessionUid,
        [.. History.Where(h => later.History.All(l => l.CarIdx != h.CarIdx)).Concat(later.History).OrderBy(h => h.CarIdx)],
        later.Classification.Count > 0 ? later.Classification : Classification,
        [.. Events, .. later.Events])
    {
        Damage = [.. Damage, .. later.Damage],
        PitStops = [.. PitStops, .. later.PitStops],
        TyreSets = [.. TyreSets.Where(t => later.TyreSets.All(l => l.CarIdx != t.CarIdx)).Concat(later.TyreSets).OrderBy(t => t.CarIdx)],
        Conditions = [.. Conditions, .. later.Conditions],
        Settings = later.Settings ?? Settings,
    };
}

/// <summary>
/// The session's assists and rules, as the game's numbers (see the export README for
/// what they mean). Assists: 0 is off for all of them.
/// </summary>
public sealed record SessionSettings
{
    public int SteeringAssist { get; init; }
    /// <summary>0 off, 1 low, 2 medium, 3 high.</summary>
    public int BrakingAssist { get; init; }
    /// <summary>1 manual, 2 manual with suggested gear, 3 automatic.</summary>
    public int GearboxAssist { get; init; }
    public int AbsAssist { get; init; }
    /// <summary>0 off, 1 medium, 2 full.</summary>
    public int TractionControlAssist { get; init; }
    public int PitAssist { get; init; }
    public int PitReleaseAssist { get; init; }
    public int ErsAssist { get; init; }
    /// <summary>0 off, 1 corners only, 2 full.</summary>
    public int DynamicRacingLine { get; init; }
    /// <summary>0 2D, 1 3D.</summary>
    public int DynamicRacingLineType { get; init; }
    public int AiDifficulty { get; init; }
    /// <summary>0 perfect, 1 approximate.</summary>
    public int ForecastAccuracy { get; init; }
    public int GameMode { get; init; }
    public int RuleSet { get; init; }
    public int EqualCarPerformance { get; init; }
    public int RecoveryMode { get; init; }
    public int FlashbackLimit { get; init; }
    /// <summary>0 simplified, 1 realistic.</summary>
    public int SurfaceType { get; init; }
    public int LowFuelMode { get; init; }
    public int RaceStarts { get; init; }
    /// <summary>0 surface only, 1 surface and carcass.</summary>
    public int TyreTemperature { get; init; }
    public int PitLaneTyreSim { get; init; }
    public int CarDamage { get; init; }
    public int CarDamageRate { get; init; }
    public int Collisions { get; init; }
    public int CornerCuttingStringency { get; init; }
    public int ParcFermeRules { get; init; }
    public int SafetyCarSetting { get; init; }
    public int RedFlags { get; init; }
    public int SafetyCarPeriods { get; init; }
    public int VirtualSafetyCarPeriods { get; init; }
    public int RedFlagPeriods { get; init; }
}

public sealed record CarTyreSets(int CarIdx, TyreSetsInfo Sets);
