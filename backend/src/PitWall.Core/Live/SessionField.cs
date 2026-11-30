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
}

public sealed record CarTyreSets(int CarIdx, TyreSetsInfo Sets);
