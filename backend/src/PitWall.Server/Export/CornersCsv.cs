using System.Globalization;
using PitWall.Core.Laps;

namespace PitWall.Server.Export;

/// <summary>
/// The corners of the track, found on your fastest timed lap, and how every lap took
/// each one (corners.csv), plus each corner over your timed laps with the theoretical
/// best (corner_summary.csv).
/// </summary>
public static class CornersCsv
{
    public sealed record Input(
        IReadOnlyList<(Lap Lap, IReadOnlyList<FrameSample>? Frames)> Mine,
        IReadOnlyList<(Lap Lap, IReadOnlyList<FrameSample>? Frames)> Field,
        double TrackLength,
        DriverLabels Drivers);

    private sealed record Measured(bool Mine, Lap Lap, IReadOnlyList<CornerMetrics?> Metrics);

    public static readonly string[] Header =
    [
        "driver", "lap", "lap_number", "kind", "lap_time_ms", "corner", "direction", "entry_m", "exit_m",
        "brake_m", "brake_peak", "lift_m", "apex_m", "min_kmh", "apex_gear", "throttle_on_m", "exit_kmh",
        "corner_ms", "stretch_ms", "stretch_delta_ms", "balance_entry_deg", "balance_apex_deg", "balance_exit_deg",
    ];

    public static readonly string[] SummaryHeader =
    [
        "corner", "direction", "from_m", "to_m", "entry_m", "apex_m", "exit_m", "reference_min_kmh", "laps",
        "best_stretch_ms", "best_lap", "mean_stretch_ms", "stretch_sd_ms", "mean_brake_m", "brake_sd_m", "mean_min_kmh", "min_kmh_sd",
    ];

    /// <summary>Every lap through every corner, and the corners themselves; empty without a lap to find them on.</summary>
    public static (IReadOnlyList<string> Corners, IReadOnlyList<string> Summary) Build(Input input)
    {
        var reference = input.Mine.Where(l => l.Lap.Kind == LapKind.Timed).MinBy(l => l.Lap.TimeMs) is { Lap: not null } mine ? mine
            : input.Field.Where(l => l.Lap.Kind == LapKind.Timed).MinBy(l => l.Lap.TimeMs);
        if (reference.Lap is null) return ([string.Join(',', Header)], [string.Join(',', SummaryHeader)]);

        var corners = CornerFinder.Find(TracePoint.Of(reference.Lap, reference.Frames), input.TrackLength);
        Measured Measure(bool mine, (Lap Lap, IReadOnlyList<FrameSample>? Frames) l)
        {
            var trace = TracePoint.Of(l.Lap, l.Frames);
            return new Measured(mine, l.Lap, [.. corners.Select(c => CornerMeasure.Measure(c, trace))]);
        }
        var measured = input.Mine.Select(l => Measure(true, l))
            .Concat(input.Field.Select(l => Measure(false, l))).ToList();
        var refMetrics = measured.First(m => m.Lap.Id == reference.Lap.Id).Metrics;

        var yours = DriverLabels.YourLapLabels(input.Mine.Select(l => l.Lap));
        var rows = new List<string> { string.Join(',', Header) };
        foreach (var m in measured)
        {
            // Named and labelled like every other file of the export, so they join on driver and lap.
            var driver = input.Drivers.NameOf(m.Lap.CarIdx);
            var label = m.Mine ? yours[m.Lap.Id] : input.Drivers.LapLabel(m.Lap.CarIdx, m.Lap.Number);
            for (var k = 0; k < corners.Count; k++)
            {
                if (m.Metrics[k] is not { } x) continue;
                var c = corners[k];
                var delta = x.StretchMs - refMetrics[k]?.StretchMs;
                rows.Add(Row(driver, label, m.Lap.Number, m.Lap.Kind.ToString().ToLowerInvariant(), m.Lap.TimeMs, c.Number, c.Direction, c.EntryM, c.ExitM,
                    x.BrakeM, x.BrakePeak, x.LiftM, x.ApexM, x.MinKmh, x.ApexGear, x.ThrottleOnM, x.ExitKmh,
                    x.CornerMs, x.StretchMs, delta, x.BalanceEntry, x.BalanceMid, x.BalanceExit));
            }
        }

        // Consistency and the theoretical best come from your timed laps only.
        // Laps go in by id: lap numbers can repeat.
        var timed = measured.Where(m => m.Mine && m.Lap.Kind == LapKind.Timed).Select(m => (m.Lap.Id, m.Metrics)).ToList();
        var summaries = CornerSummaries.Of(corners, timed);
        var summary = new List<string> { string.Join(',', SummaryHeader) };
        foreach (var s in summaries)
        {
            var c = s.Corner;
            summary.Add(Row(c.Number, c.Direction, c.FromM, c.ToM, c.EntryM, c.ApexM, c.ExitM, c.MinSpeed, s.Laps,
                s.BestStretchMs, s.BestLap is { } bl ? yours[bl] : null, s.MeanStretchMs, s.StretchSdMs, s.MeanBrakeM, s.BrakeSdM, s.MeanMinKmh, s.MinKmhSd));
        }
        summary.Add(Row("theoretical best", null, 0, input.TrackLength, null, null, null, null, timed.Count, CornerSummaries.TheoreticalBestMs(summaries)));
        return (rows, summary);
    }

    private static string Row(params object?[] cells) => string.Join(',', cells.Select(Cell));

    private static string Cell(object? v) => v switch
    {
        null => "",
        double d when !double.IsFinite(d) => "",
        double d => Math.Round(d, 2).ToString(CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        string s when s.IndexOfAny([',', '"', '\n']) >= 0 => $"\"{s.Replace("\"", "\"\"", StringComparison.Ordinal)}\"",
        _ => v.ToString() ?? "",
    };
}
