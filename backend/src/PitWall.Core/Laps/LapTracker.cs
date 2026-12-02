using PitWall.Core.Live;

namespace PitWall.Core.Laps;

/// <summary>Everything the lap tracker knows, sent to a dashboard when it connects or the session changes.</summary>
public sealed record LapHistory
{
    public required string SessionUid { get; init; }
    public required int PlayerIdx { get; init; }
    public required int? PlayerBestLapId { get; init; }
    /// <summary>Every player lap, oldest first.</summary>
    public required IReadOnlyList<Lap> Laps { get; init; }
    /// <summary>Other drivers' fastest laps.</summary>
    public required IReadOnlyList<Lap> DriverBests { get; init; }
    /// <summary>One point per outline bin, null where the circuit is not known yet.</summary>
    public required IReadOnlyList<OutlinePoint?> Outline { get; init; }
    public required IReadOnlyList<MiniSector?> Minis { get; init; }
    public required IReadOnlyList<MiniSector?> LastMinis { get; init; }
    /// <summary>The player's current lap so far.</summary>
    public required IReadOnlyList<Sample> Current { get; init; }
    /// <summary>Your fastest laps on this track from earlier sessions, fastest first.</summary>
    public IReadOnlyList<Lap> SavedLaps { get; init; } = [];
}

/// <summary>Samples of the player's current lap from index <see cref="From"/> on; replaces anything the client has past it.</summary>
public sealed record CurrentLapChange(int From, IReadOnlyList<Sample> Samples);

/// <summary>
/// What changed since the previous delta. Applying a delta is idempotent, so a
/// client that received a history slightly newer than a delta still ends up right.
/// </summary>
public sealed record LapDelta
{
    public required int PlayerIdx { get; init; }
    public required int? PlayerBestLapId { get; init; }
    public required IReadOnlyList<MiniSector?> Minis { get; init; }
    public required IReadOnlyList<MiniSector?> LastMinis { get; init; }
    public required CurrentLapChange Current { get; init; }
    public required IReadOnlyList<Lap> AddedLaps { get; init; }
    public required IReadOnlyList<int> RemovedLapIds { get; init; }
    /// <summary>Drivers whose fastest lap improved.</summary>
    public required IReadOnlyList<Lap> DriverBests { get; init; }
    public required IReadOnlyList<OutlinePatch> Outline { get; init; }
}

/// <summary>
/// Accumulates lap history from snapshots: the track outline (learned from car
/// positions), mini-sector times for every car, and archived laps with traces.
/// Not thread-safe: callers serialise access.
/// </summary>
public sealed class LapTracker
{
    public const int MiniSectors = MiniSectorTimer.Count;
    public const int OutlineBins = TrackOutline.Bins;

    private readonly TrackOutline _outline = new();
    private readonly MiniSectorTimer _minis = new();
    private LapArchive _archive;
    /// <summary>
    /// Your laps of sessions left before this one, most recent last, kept for their export
    /// and resumed if the game comes back to one of them.
    /// </summary>
    private readonly List<(string Uid, LapArchive Archive, int PlayerIdx)> _left = [];

    /// <summary>Sessions with laps kept besides the current one.</summary>
    public const int SessionsKept = 3;

    /// <summary>The session left most recently in which you drove laps.</summary>
    private (string Uid, LapArchive Archive, int PlayerIdx)? _previous => _left.Count > 0 ? _left[^1] : null;

    private (LapArchive Archive, int PlayerIdx)? Kept(string uid) =>
        uid == SessionUid ? (_archive, PlayerIdx) : _left.FindLast(k => k.Uid == uid) is { Archive: not null } k ? (k.Archive, k.PlayerIdx) : null;
    private int _deltaPlayerIdx = -1;
    /// <summary>Set once cars arrive frame by frame; snapshots then record nothing.</summary>
    private bool _byFrame;

    public LapTracker() => _archive = new LapArchive(_minis);

    public string SessionUid { get; private set; } = "";

    /// <summary>Increments whenever a new session resets the history.</summary>
    public int Generation { get; private set; }

    public int PlayerIdx { get; private set; } = -1;

    /// <summary>Laps are recorded from game frames; snapshots then record nothing.</summary>
    public bool RecordsByFrame => _byFrame;

    public IReadOnlyList<Lap> Laps => _archive.Laps;
    public Lap? PlayerBestLap => _archive.Best(PlayerIdx);
    public IReadOnlyList<Sample> Current => _archive.Current(PlayerIdx);
    public IReadOnlyList<MiniSector?> Minis => _minis.Current(PlayerIdx);
    public IReadOnlyList<MiniSector?> LastMinis => _minis.Last(PlayerIdx);
    public IReadOnlyList<OutlinePoint?> Outline => _outline.Points();
    public int OutlineFilled => _outline.Filled;

    /// <summary>Every other driver's fastest valid lap, fastest first.</summary>
    public IReadOnlyList<Lap> DriverBests() => _archive.Bests(exceptCarIdx: PlayerIdx);

    public void Update(Snapshot snapshot)
    {
        if (snapshot.Session is not { } session) return;
        if (session.Uid != SessionUid) Reset(session.Uid);

        if (_byFrame) return;
        foreach (var car in snapshot.Cars)
        {
            if (car.IsPlayer) PlayerIdx = car.Idx;
            Record(car, session, car.IsPlayer ? snapshot.Player?.Setup : null);
        }
    }

    /// <summary>
    /// Records every car from one game frame. Once frames arrive, laps are recorded at
    /// the game's full UDP rate rather than at the snapshot rate.
    /// </summary>
    public void RecordFrame(GameFrame frame)
    {
        if (frame.Session.Uid != SessionUid) Reset(frame.Session.Uid);
        _byFrame = true;
        foreach (var (car, detail) in frame.Cars)
        {
            if (car.IsPlayer) PlayerIdx = car.Idx;
            Record(car, frame.Session, car.IsPlayer ? frame.Setup : null, detail, frame.Flashback);
        }
    }

    /// <summary>Full-rate frames of one of your laps; null when the lap was not recorded by frame or is too old.</summary>
    public IReadOnlyList<FrameSample>? Detail(int lapId) => _archive.Detail(lapId);

    /// <summary>The session before this one in which you drove laps; null when there was none.</summary>
    public string? PreviousSessionUid => _previous?.Uid;

    /// <summary>
    /// Your laps with their full-rate frames, oldest first, of this session or of the
    /// previous one; empty for any other session.
    /// </summary>
    /// <summary>The previous session's laps as a history, for exporting it; null when there is none.</summary>
    public LapHistory? PreviousHistory() => _previous is not { } p ? null : new LapHistory
    {
        SessionUid = p.Uid,
        PlayerIdx = p.PlayerIdx,
        PlayerBestLapId = p.Archive.Best(p.PlayerIdx)?.Id,
        Laps = [.. p.Archive.Laps],
        DriverBests = p.Archive.Bests(exceptCarIdx: p.PlayerIdx),
        // Live-only parts of a history: the map, the minis and the lap in progress.
        Outline = [],
        Minis = [],
        LastMinis = [],
        Current = [],
    };

    /// <summary>
    /// Your laps and the other drivers' fastest of this session or the previous one,
    /// each with its full-rate frames when they were kept. Empty for other sessions.
    /// </summary>
    public (IReadOnlyList<(Lap Lap, IReadOnlyList<FrameSample>? Frames)> Mine, IReadOnlyList<(Lap Lap, IReadOnlyList<FrameSample>? Frames)> Field) LapsOf(string sessionUid)
    {
        if (Kept(sessionUid) is not var (archive, playerIdx)) return ([], []);
        return ([.. archive.Laps.Select(l => (l, archive.Detail(l.Id)))],
            [.. archive.Bests(exceptCarIdx: playerIdx).Select(l => (l, archive.Detail(l.Id)))]);
    }

    /// <summary>Other drivers' fastest laps with their full-rate frames, of this session or the previous one.</summary>
    public IReadOnlyList<(Lap Lap, IReadOnlyList<FrameSample> Frames)> FieldFramesOf(string sessionUid) =>
        Kept(sessionUid) is var (archive, playerIdx) ? archive.BestFrames(exceptCarIdx: playerIdx) : [];

    public IReadOnlyList<(Lap Lap, IReadOnlyList<FrameSample> Frames)> FramesOf(string sessionUid)
    {
        if (Kept(sessionUid) is not var (archive, _)) return [];
        var result = new List<(Lap, IReadOnlyList<FrameSample>)>();
        foreach (var lap in archive.Laps)
            if (archive.Detail(lap.Id) is { } frames) result.Add((lap, frames));
        return result;
    }

    /// <param name="flashback">Recording by frame: whether the game reported a flashback; null from snapshots.</param>
    private void Record(CarRow car, SessionInfo session, SetupInfo? setup, FrameSample? detail = null, bool? flashback = null)
    {
        double trackLength = session.TrackLength > 0 ? session.TrackLength : 1;
        // Order matters: archiving a lap reads the mini sectors the timer just closed.
        _minis.Update(car, trackLength, session.SafetyCar == 3);
        _outline.Learn(car, trackLength);
        _archive.Record(car, session, setup, detail, flashback);
    }

    /// <summary>Starts every car's lap in progress over; finished laps are kept. See <see cref="LapArchive.RestartLapsInProgress"/>.</summary>
    public void RestartLapsInProgress() => _archive.RestartLapsInProgress();

    public LapHistory History() => new()
    {
        SessionUid = SessionUid,
        PlayerIdx = PlayerIdx,
        PlayerBestLapId = PlayerBestLap?.Id,
        Laps = [.. Laps],
        DriverBests = DriverBests(),
        Outline = Outline,
        Minis = [.. Minis],
        LastMinis = [.. LastMinis],
        Current = [.. Current],
    };

    /// <summary>Changes since the previous call.</summary>
    public LapDelta TakeDelta()
    {
        var (from, samples) = _archive.TakeCurrentChanges(PlayerIdx);
        if (PlayerIdx != _deltaPlayerIdx)
        {
            // A different car's lap: resend it from the start.
            (from, samples) = (0, [.. Current]);
            _deltaPlayerIdx = PlayerIdx;
        }
        var (added, removed, bests) = _archive.TakeArchiveChanges();

        return new LapDelta
        {
            PlayerIdx = PlayerIdx,
            PlayerBestLapId = PlayerBestLap?.Id,
            Minis = [.. Minis],
            LastMinis = [.. LastMinis],
            Current = new CurrentLapChange(from, samples),
            AddedLaps = added,
            RemovedLapIds = removed,
            DriverBests = [.. bests.Where(l => l.CarIdx != PlayerIdx)],
            Outline = _outline.TakePatches(),
        };
    }

    private void Reset(string uid)
    {
        var playerIdx = PlayerIdx;
        Generation++;
        PlayerIdx = -1;
        _byFrame = false;
        _outline.Clear();
        _minis.Clear();
        // A session you drove in stays available for a while.
        // The lap you were on when the session ended is kept, as partial.
        if (playerIdx >= 0) _archive.ArchiveLapInProgress(playerIdx);
        if (_archive.Laps.Count > 0)
        {
            _archive.ReleaseCurrentLaps();
            _left.Add((SessionUid, _archive, playerIdx));
            if (_left.Count > SessionsKept) _left.RemoveAt(0);
        }
        var back = _left.FindLastIndex(k => k.Uid == uid);
        if (back >= 0)
        {
            // The game came back to a session it had left (A → B → A): carry on with its laps.
            (_archive, PlayerIdx) = (_left[back].Archive, _left[back].PlayerIdx);
            _left.RemoveAt(back);
            // Where each car was is stale: their laps in progress start over, as partial.
            _archive.RestartLapsInProgress();
        }
        else
        {
            _archive = new LapArchive(_minis);
        }
        SessionUid = uid;
    }
}
