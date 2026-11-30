using PitWall.Core.Live;

namespace PitWall.Server.Export;

/// <summary>
/// The whole field's session for the export: every car's laps and tyre stints, the
/// final classification and the full event log. Served as JSON; the dashboard turns
/// it into CSV files next to its own.
/// </summary>
public sealed record SessionField(
    string SessionUid,
    IReadOnlyList<CarHistory> History,
    IReadOnlyList<ClassificationRow> Classification,
    IReadOnlyList<LoggedEvent> Events);
