using System.Globalization;
using System.Text;
using PitWall.Core.Laps;

namespace PitWall.Server.Export;

/// <summary>
/// Your laps at the game's full rate, one row per frame, as CSV. Built line by line so
/// tens of megabytes stream out without being held in memory twice.
/// </summary>
public static class FramesCsv
{
    private static readonly string[] Wheels = ["rl", "rr", "fl", "fr"];
    private static readonly string[] ErsModes = ["none", "medium", "hotlap", "boost"];
    private static readonly string[] Surfaces =
        ["tarmac", "rumble strip", "concrete", "rock", "gravel", "mud", "sand", "grass", "water", "cobblestone", "metal", "ridged"];

    private static IEnumerable<string> PerWheel(string name, string unit) => Wheels.Select(w => $"{name}_{w}{unit}");

    public static readonly string[] Header =
    [
        "lap", "lap_number", "kind", "session_time_s", "distance_m", "time_ms", "speed_kmh", "throttle", "brake", "steer",
        "clutch", "gear", "rpm", "g_lat", "g_lon", "g_vert", "x", "y", "z", "position", "gap_ahead_ms", "ahead_m",
        "ers_j", "ers_mode", "deployed_lap_j", "harvested_lap_j", "ice_kw", "mguk_kw", "overtake", "overtake_available", "aero_mode",
        .. PerWheel("slip", "_pct"), .. PerWheel("slip_angle", "_deg"),
        .. PerWheel("tyre_surface", "_c"), .. PerWheel("tyre_inner", "_c"), .. PerWheel("tyre_pressure", "_psi"),
        .. PerWheel("brake_temp", "_c"), .. PerWheel("suspension", "_mm"), .. PerWheel("load", "_n"), .. PerWheel("surface", ""),
        "ride_height_front_mm", "ride_height_rear_mm",
        "brake_bias_pct", "fuel_mix", "traction_control", "abs", "pit_limiter", "flag",
        "balance_deg", "side_slip_deg", "yaw_rate_deg_s", "wheel_angle_deg", "roll_front_deg", "roll_rear_deg", "pitch_deg",
        .. PerWheel("wheel_speed", "_kmh"), .. PerWheel("lat_force", "_n"), .. PerWheel("long_force", "_n"), .. PerWheel("camber", "_deg"),
    ];

    private static readonly string[] FuelMixes = ["lean", "standard", "rich", "max"];
    private static readonly string[] TractionControls = ["off", "medium", "full"];
    private static readonly string[] Flags = ["none", "green", "blue", "yellow"];

    /// <summary>The header line, then one line per frame of each lap, in lap order.</summary>
    /// <param name="drivers">
    /// For other drivers' laps: who drove each car, written in a leading driver column, and
    /// the lap labels the rest of the export uses ("ALO L5").
    /// </param>
    /// <param name="yours">Labels of your laps by lap id (see <see cref="DriverLabels.YourLapLabels"/>); "L{number}" without.</param>
    public static IEnumerable<string> Lines(IEnumerable<(Lap Lap, IReadOnlyList<FrameSample> Frames)> laps, DriverLabels? drivers = null,
        IReadOnlyDictionary<int, string>? yours = null)
    {
        yield return drivers is null ? string.Join(',', Header) : "driver," + string.Join(',', Header);
        var line = new StringBuilder(1024);
        foreach (var (lap, frames) in laps)
        {
            var driver = drivers?.NameOf(lap.CarIdx);
            var label = drivers is null ? yours?.GetValueOrDefault(lap.Id) ?? $"L{lap.Number}" : drivers.LapLabel(lap.CarIdx, lap.Number);
            var prefix = (driver is null ? "" : Quote(driver) + ",") + $"{Quote(label)},{lap.Number},{Kind(lap.Kind)},";
            // Only your car sends extended motion; on other laps those columns stay empty rather than zero.
            var motion = frames.Any(f => f.SlipAngle != default || f.Slip != default);
            foreach (var f in frames)
            {
                line.Clear().Append(prefix);
                Num(line, f.SessionTime, 3); Num(line, f.D, 2); Num(line, f.T, 0); Num(line, f.Speed, 1);
                Num(line, f.Throttle, 3); Num(line, f.Brake, 3); Num(line, f.Steer, 3);
                Num(line, f.Clutch); Num(line, f.Gear); Num(line, f.Rpm);
                Num(line, f.GLat, 3); Num(line, f.GLon, 3); Num(line, f.GVert, 3);
                Num(line, f.X, 2); Num(line, f.Y, 2); Num(line, f.Z, 2);
                Num(line, f.Pos); Num(line, f.GapMs); Num(line, f.AheadM, 1);
                Num(line, f.Ers, 0); Text(line, f.ErsMode < ErsModes.Length ? ErsModes[f.ErsMode] : f.ErsMode.ToString(CultureInfo.InvariantCulture));
                Num(line, f.DeployedLapJ, 0); Num(line, f.HarvestedLapJ, 0); Num(line, f.IceKw, 1); Num(line, f.MgukKw, 1);
                Text(line, f.Overtake ? "true" : "false"); Text(line, f.OvertakeAvailable ? "true" : "false"); Num(line, f.Aero);
                Wheel(line, f.Slip, 2, motion); Wheel(line, f.SlipAngle, 2, motion);
                Wheel(line, f.TyreSurface, 0); Wheel(line, f.TyreInner, 0); Wheel(line, f.TyrePressure, 2);
                Wheel(line, f.BrakeTemp, 0); Wheel(line, f.Suspension, 2, motion); Wheel(line, f.Load, 0, motion);
                for (var w = 0; w < 4; w++) Text(line, Surface(f.Surface[w]));
                Num(line, motion ? f.RideFront : double.NaN, 1); Num(line, motion ? f.RideRear : double.NaN, 1);
                Num(line, f.BrakeBias); Text(line, Name(FuelMixes, f.FuelMix)); Text(line, Name(TractionControls, f.TractionControl));
                Text(line, f.Abs ? "true" : "false"); Text(line, f.PitLimiter ? "true" : "false"); Text(line, Name(Flags, f.Flag));
                foreach (var v in new[] { f.Balance, f.SideSlip, f.YawRate, f.WheelAngle, f.RollFront, f.RollRear, f.Pitch })
                    Num(line, motion ? v : double.NaN, 2);
                Wheel(line, f.WheelSpeed, 1, motion); Wheel(line, f.LatForce, 0, motion); Wheel(line, f.LongForce, 0, motion); Wheel(line, f.Camber, 2, motion);
                line.Length--; // trailing comma
                yield return line.ToString();
            }
        }
    }

    private static string Kind(LapKind kind) => kind.ToString().ToLowerInvariant();

    private static string Surface(float s) => s >= 0 && s < Surfaces.Length ? Surfaces[(int)s] : ((int)s).ToString(CultureInfo.InvariantCulture);

    private static void Num(StringBuilder b, double v, int digits)
    {
        if (double.IsFinite(v)) b.Append(Math.Round(v, digits, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture));
        b.Append(',');
    }

    private static void Num(StringBuilder b, long v) => b.Append(v.ToString(CultureInfo.InvariantCulture)).Append(',');

    private static void Text(StringBuilder b, string v) => b.Append(v).Append(',');

    private static void Wheel(StringBuilder b, Wheel4 w, int digits, bool known = true)
    {
        for (var i = 0; i < 4; i++) Num(b, known ? w[i] : double.NaN, digits);
    }

    private static string Name(string[] names, int v) => v >= 0 && v < names.Length ? names[v] : v.ToString(CultureInfo.InvariantCulture);

    /// <summary>Driver names can hold commas or quotes.</summary>
    private static string Quote(string v) => v.IndexOfAny([',', '"', '\n']) < 0 ? v : $"\"{v.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
}
