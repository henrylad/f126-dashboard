using PitWall.Core.Live;

namespace PitWall.Core.Laps;

/// <summary>Where a car was on its lap at the previous update.</summary>
internal readonly record struct LapPosition(int Lap, double D, double T);

internal static class LapRules
{
    /// <summary>Ignore pit/garage status for this long after a lap starts (status can lag the line).</summary>
    public const double LapStartGraceMs = 1500;

    /// <summary>On a timed lap on track — not in the garage, pit lane, an out-lap or an in-lap.</summary>
    public static bool OnTimedLap(CarRow c) => c.PitStatus == 0 && c.DriverStatus is 1 or 4;

    /// <summary>
    /// Whether the car started a new lap since the previous update. The lap number
    /// normally increments at the line, but around the pits the game keeps it: it
    /// restarts the lap timer at the line after a pit stop, and on an out-lap from the
    /// garage (qualifying, practice) it holds the timer at zero until the line.
    /// </summary>
    /// <param name="formationLap">The formation lap crosses the line with the timer at zero too, but no lap starts there.</param>
    public static bool LapStarted(LapPosition prev, CarRow c, double trackLength, bool formationLap = false)
    {
        if (c.Lap != prev.Lap) return true;
        var crossedLine = c.LapDistance < 300 && (prev.D < 0 || prev.D > trackLength - 300);
        if (!crossedLine) return false;
        var timerReset = c.CurrentLapMs + 1000 < prev.T;
        var timerHeld = !formationLap && prev.T < 1000 && c.CurrentLapMs < 1000;
        return timerReset || timerHeld;
    }
}
