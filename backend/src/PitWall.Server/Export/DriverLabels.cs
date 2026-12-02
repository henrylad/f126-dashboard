using System.Globalization;
using System.Text;
using PitWall.Core.Laps;

namespace PitWall.Server.Export;

/// <summary>
/// Who drove each car of a session and how their laps are labelled, the same way the
/// dashboard labels them in the files it builds (frontend/src/lib/driverLabels.ts), so
/// every file of an export can be joined on its lap column. Your laps are "L7"; another
/// driver's are their three-letter code and the lap, "ALM L5". When codes would clash
/// (two drivers share one, or the game sent no names and every car is "Car n") the full
/// name is used, and when names clash too, the car number is added.
/// </summary>
public sealed class DriverLabels
{
    private readonly Dictionary<int, string> _names;
    private readonly Dictionary<int, string> _labels = [];

    /// <param name="names">Each car's name by index, as far as known; other cars are "Car n".</param>
    /// <param name="playerIdx">Your car, whose laps are labelled by lap number alone.</param>
    /// <param name="cars">Cars whose laps are exported; unnamed ones are "Car n" and take part in the clash check like the rest.</param>
    public DriverLabels(IReadOnlyDictionary<int, string> names, int playerIdx, IEnumerable<int>? cars = null)
    {
        _names = new Dictionary<int, string>(names);
        foreach (var idx in cars ?? []) _names.TryAdd(idx, FallbackName(idx));
        PlayerIdx = playerIdx;
        var others = _names.Where(kv => kv.Key != playerIdx).ToList();
        foreach (var (idx, name) in others)
        {
            var code = Code(name);
            _labels[idx] = code.Length > 0 && others.Count(o => Code(o.Value) == code) == 1 ? code
                : others.Count(o => o.Value == name) == 1 ? name
                : string.Create(CultureInfo.InvariantCulture, $"{name} #{idx + 1}");
        }
    }

    public int PlayerIdx { get; }

    public string NameOf(int idx) => _names.TryGetValue(idx, out var name) ? name : FallbackName(idx);

    /// <summary>A lap's label: "L7" for yours, "ALM L5" for another driver's.</summary>
    public string LapLabel(int carIdx, int lapNumber) =>
        carIdx == PlayerIdx ? string.Create(CultureInfo.InvariantCulture, $"L{lapNumber}")
        : string.Create(CultureInfo.InvariantCulture, $"{DriverLabel(carIdx)} L{lapNumber}");

    private string DriverLabel(int idx) => _labels.TryGetValue(idx, out var label) ? label : Code(FallbackName(idx));

    /// <summary>
    /// Labels of your laps by lap id: "L7", and when the game numbers a lap the same as an
    /// earlier one (in qualifying it can keep the lap number through the garage), "L7b",
    /// "L7c" and on, so no two laps share a label. Labelled in the order given (oldest
    /// first), the same as yourLapLabels() in the dashboard.
    /// </summary>
    public static Dictionary<int, string> YourLapLabels(IEnumerable<Lap> laps)
    {
        var seen = new Dictionary<int, int>();
        var labels = new Dictionary<int, string>();
        foreach (var lap in laps)
        {
            var n = seen.GetValueOrDefault(lap.Number);
            seen[lap.Number] = n + 1;
            labels[lap.Id] = string.Create(CultureInfo.InvariantCulture, $"L{lap.Number}") + (n == 0 ? "" : ((char)('a' + Math.Min(n, 25))).ToString());
        }
        return labels;
    }

    public static string FallbackName(int idx) => string.Create(CultureInfo.InvariantCulture, $"Car {idx + 1}");

    /// <summary>
    /// The first three letters of a name in capitals, "ALMEIDA" → "ALM", exactly as the
    /// dashboard's code(): letters A–Z and À–ÿ only, cut to three, then upper-cased the
    /// way JavaScript does it (ß becomes SS).
    /// </summary>
    public static string Code(string name)
    {
        var letters = new StringBuilder(3);
        foreach (var ch in name)
        {
            if (letters.Length == 3) break;
            if (ch is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= 'À' and <= 'ÿ')) letters.Append(ch);
        }
        return letters.ToString().ToUpperInvariant().Replace("ß", "SS", StringComparison.Ordinal).Replace("ÿ", "Ÿ", StringComparison.Ordinal);
    }
}
