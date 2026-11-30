namespace PitWall.Core.Live;

/// <summary>Names for the numeric codes in event, lap and classification packets.</summary>
public static class RaceControlNames
{
    public static readonly string[] PenaltyTypes =
    [
        "Drive through", "Stop go", "Grid penalty", "Penalty reminder", "Time penalty", "Warning",
        "Disqualified", "Removed from formation lap", "Parked too long timer", "Tyre regulations",
        "This lap invalidated", "This and next lap invalidated", "This lap invalidated without reason",
        "This and next lap invalidated without reason", "This and previous lap invalidated",
        "This and previous lap invalidated without reason", "Retired", "Black flag timer",
    ];

    public static readonly string[] Infringements =
    [
        "Blocking by slow driving", "Blocking by wrong way driving", "Reversing off the start line",
        "Big collision", "Small collision", "Collision failed to hand back position (single)",
        "Collision failed to hand back position (multiple)", "Corner cutting gained time",
        "Corner cutting overtake (single)", "Corner cutting overtake (multiple)", "Crossed pit exit lane",
        "Ignoring blue flags", "Ignoring yellow flags", "Ignoring drive through", "Too many drive throughs",
        "Drive through reminder: serve within n laps", "Drive through reminder: serve this lap",
        "Pit lane speeding", "Parked for too long", "Ignoring tyre regulations", "Too many penalties",
        "Multiple warnings", "Approaching disqualification", "Tyre regulations select single",
        "Tyre regulations select multiple", "Lap invalidated: corner cutting", "Lap invalidated: running wide",
        "Corner cutting ran wide gained time (minor)", "Corner cutting ran wide gained time (significant)",
        "Corner cutting ran wide gained time (extreme)", "Lap invalidated: wall riding",
        "Lap invalidated: flashback used", "Lap invalidated: reset to track", "Blocking the pit lane",
        "Jump start", "Safety car to car collision", "Safety car illegal overtake",
        "Safety car exceeding allowed pace", "Virtual safety car exceeding allowed pace",
        "Formation lap below allowed speed", "Formation lap parking", "Retired: mechanical failure",
        "Retired: terminally damaged", "Safety car falling too far back", "Black flag timer",
        "Unserved stop go penalty", "Unserved drive through penalty", "Engine component change",
        "Gearbox change", "Parc fermé change", "League grid penalty", "Retry penalty", "Illegal time gain",
        "Mandatory pit stop", "Attribute assigned",
    ];

    public static readonly string[] SafetyCarTypes = ["None", "Safety Car", "Virtual Safety Car", "Formation lap"];

    public static readonly string[] SafetyCarPhases = ["deployed", "returning", "returned", "resume race"];

    public static readonly string[] CollisionSeverity = ["low", "medium", "high"];

    public static readonly string[] ResultStatus =
        ["invalid", "inactive", "active", "finished", "did not finish", "disqualified", "not classified", "retired"];

    public static readonly string[] ResultReason =
    [
        "invalid", "retired", "finished", "terminal damage", "inactive", "not enough laps completed",
        "black flagged", "red flagged", "mechanical failure", "session skipped", "session simulated",
    ];

    /// <summary>The name at <paramref name="index"/>, or the number itself when it is out of range.</summary>
    public static string Name(string[] names, int index) =>
        index >= 0 && index < names.Length ? names[index] : index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Whether an infringement is about track limits (corner cutting, running wide).</summary>
    public static bool IsTrackLimits(int infringement) => infringement is 7 or 8 or 9 or 25 or 26 or 27 or 28 or 29;
}
