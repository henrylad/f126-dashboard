using PitWall.Core.Live;

namespace PitWall.Core.Laps;

/// <summary>
/// Records every car's telemetry along its lap and archives the lap when it ends.
/// The player keeps every lap; other drivers only keep their fastest.
/// </summary>
internal sealed class LapArchive(MiniSectorTimer minis)
{
    /// <summary>Oldest laps are dropped beyond this (the best lap is always kept).</summary>
    private const int MaxLaps = 150;

    /// <summary>
    /// Full-rate frames are kept for this many of your latest laps (plus the best), about
    /// 1 MB each at 60 Hz. Older laps keep their thinned trace only.
    /// </summary>
    public const int MaxDetailLaps = 40;

    /// <summary>What happened during a car's current lap, to classify it when it ends.</summary>
    private sealed class LapFlags(bool fromLine)
    {
        public readonly bool FromLine = fromLine;
        public bool Out, In, Pit, Invalid, Flashback;
        /// <summary>The safety car seen during the lap; a full Safety Car outranks the VSC.</summary>
        public int SafetyCar;
        public bool Yellow, Blue;
    }

    private sealed class CarRecorder(LapArchive archive)
    {
        public LapPosition? Prev;
        public readonly LapBuffer<Sample> Current = new(archive._samplePool);
        /// <summary>Full-rate frames of the current lap, when recording by frame.</summary>
        public LapBuffer<FrameSample> Detail = new(archive._framePool);
        /// <summary>Lowest index of <see cref="Current"/> changed since the last delta.</summary>
        public int CurrentChangedFrom;
        public LapFlags Flags = new(fromLine: false);
        /// <summary>Updates since the lap started, to judge pit and garage status once it has settled.</summary>
        public int Updates;
        public int DriverStatus = -1;
        /// <summary>The game's sector 1 and 2 times of this lap, once it gave them.</summary>
        public int? GameS1, GameS2;
        /// <summary>The car and session as last recorded, to archive the lap in progress when the session ends.</summary>
        public CarRow? LastCar;
        public SessionInfo? LastSession;
        public double? FuelStartKg;
        public double? WearStartPct;
        public IReadOnlyList<double>? WearStart;
        public (int All, int TrackLimits)? WarningsStart;
        public Lap? Best;
        /// <summary>The latest setup seen (player only), so a lap keeps the setup it ended with.</summary>
        public SetupInfo? Setup;
    }

    private static readonly List<Sample> NoSamples = [];

    /// <summary>Chunks of laps in progress, reused from lap to lap.</summary>
    private readonly ChunkPool<Sample> _samplePool = new();
    private readonly ChunkPool<FrameSample> _framePool = new();
    private readonly Dictionary<int, CarRecorder> _recorders = [];
    private readonly List<Lap> _laps = [];
    private readonly Dictionary<int, IReadOnlyList<FrameSample>> _details = [];
    /// <summary>Other drivers' fastest laps' frames, by car.</summary>
    private readonly Dictionary<int, (int LapId, IReadOnlyList<FrameSample> Frames)> _bestDetails = [];
    private int _lapSeq;

    private readonly List<Lap> _addedLaps = [];
    private readonly List<int> _removedLapIds = [];
    private readonly Dictionary<int, Lap> _changedBests = [];

    /// <summary>Every completed player lap this session, oldest first.</summary>
    public IReadOnlyList<Lap> Laps => _laps;

    public IReadOnlyList<Sample> Current(int carIdx) => _recorders.TryGetValue(carIdx, out var r) ? r.Current : NoSamples;

    /// <summary>Full-rate frames of one of your laps, or null when they were not kept.</summary>
    public IReadOnlyList<FrameSample>? Detail(int lapId) =>
        _details.GetValueOrDefault(lapId) ?? _bestDetails.Values.FirstOrDefault(b => b.LapId == lapId).Frames;

    /// <summary>Every other driver's fastest lap with its full-rate frames, fastest first.</summary>
    public List<(Lap Lap, IReadOnlyList<FrameSample> Frames)> BestFrames(int exceptCarIdx) =>
        [.. Bests(exceptCarIdx)
            .Where(l => _bestDetails.TryGetValue(l.CarIdx, out var b) && b.LapId == l.Id)
            .Select(l => (l, _bestDetails[l.CarIdx].Frames))];

    public Lap? Best(int carIdx) => _recorders.TryGetValue(carIdx, out var r) ? r.Best : null;

    /// <summary>Every car's fastest valid lap except <paramref name="exceptCarIdx"/>'s, fastest first.</summary>
    public List<Lap> Bests(int exceptCarIdx) =>
        [.. _recorders.Where(kv => kv.Key != exceptCarIdx && kv.Value.Best is not null)
            .Select(kv => kv.Value.Best!)
            .OrderBy(l => l.TimeMs)];

    /// <summary>
    /// Drops every car's lap in progress (samples and full-rate frames) but keeps the
    /// finished laps. For a session that has ended: only its archived laps are exported.
    /// </summary>
    public void ReleaseCurrentLaps()
    {
        foreach (var r in _recorders.Values)
        {
            r.Current.Clear();
            r.Detail.Clear();
        }
        _samplePool.Clear();
        _framePool.Clear();
    }

    /// <summary>
    /// Starts every car's lap in progress over, as if each car had just been seen: its
    /// samples and frames are dropped and the next lap counts as partial. For when
    /// recording a frame failed halfway, leaving the laps in progress inconsistent.
    /// </summary>
    public void RestartLapsInProgress()
    {
        foreach (var r in _recorders.Values)
        {
            r.Prev = null;
            r.Current.Clear();
            r.Detail = new LapBuffer<FrameSample>(_framePool);
            r.CurrentChangedFrom = 0;
            r.Flags = new LapFlags(fromLine: false);
        }
    }

    public void Clear()
    {
        _recorders.Clear();
        _laps.Clear();
        _details.Clear();
        _bestDetails.Clear();
        _lapSeq = 0;
        _addedLaps.Clear();
        _removedLapIds.Clear();
        _changedBests.Clear();
    }

    /// <summary>Updates after a lap starts before its status counts even with the lap timer held (about 1.5 s at 60 Hz).</summary>
    private const int StatusGraceUpdates = 90;

    /// <param name="setup">The player's current setup; null for other cars.</param>
    /// <param name="detail">The player's full frame, when recording by frame.</param>
    /// <param name="flashback">
    /// Whether the game reported a flashback since the previous update; null when not known
    /// (recording from snapshots), and then a jump back along the lap counts as one.
    /// </param>
    public void Record(CarRow car, SessionInfo session, SetupInfo? setup = null, FrameSample? detail = null, bool? flashback = null)
    {
        if (!_recorders.TryGetValue(car.Idx, out var r)) _recorders[car.Idx] = r = new CarRecorder(this);

        var trackLength = session.TrackLength > 0 ? session.TrackLength : 1;
        var prev = r.Prev;
        r.Prev = new LapPosition(car.Lap, car.LapDistance, car.CurrentLapMs);
        // Driving into the garage ends the lap: the out-lap after it is a lap of its own.
        var intoGarage = prev is not null && car.DriverStatus == 0 && r.DriverStatus is not (0 or -1);
        r.DriverStatus = car.DriverStatus;
        if (prev is not { } p || intoGarage || LapRules.LapStarted(p, car, trackLength, session.SafetyCar == 3))
        {
            // The stretch from the pit-lane line into the garage isn't worth a lap of its own.
            var worthKeeping = r.Current.Count > 20 && (!intoGarage || r.Current[^1].D - r.Current[0].D >= trackLength / 2);
            if (prev is { } last && worthKeeping) Archive(r, last, car, session);
            // Back to the pool for the next lap, unless the archive took the frames.
            r.Current.Clear();
            r.Detail.Clear();
            r.CurrentChangedFrom = 0;
            // A lap only counts if we saw it start at the line: after a line crossing, or
            // when the car is first seen right on it with the lap timer just started.
            var fromLine = prev is not null || (car.LapDistance is >= 0 and < 50 && car.CurrentLapMs < 500);
            r.Flags = new LapFlags(fromLine);
            r.Updates = 0;
            r.GameS1 = r.GameS2 = null;
            r.FuelStartKg = fromLine ? car.FuelKg : null;
            r.WearStartPct = fromLine ? car.TyreWearAvg : null;
            r.WearStart = !fromLine || car.TyreWear.Count != 4 ? null : car.TyreWear;
            r.WarningsStart = fromLine ? (car.TotalWarnings, car.CornerCuttingWarnings) : null;
        }
        if (setup is not null) r.Setup = setup;
        r.LastCar = car;
        r.LastSession = session;
        r.Updates++;
        // The game's sector times, once it has moved past each sector (they lag the line).
        if (car.Sector >= 1 && car.Sector1Ms > 0) r.GameS1 = car.Sector1Ms;
        if (car.Sector >= 2 && car.Sector2Ms > 0) r.GameS2 = car.Sector2Ms;
        if (flashback == true) r.Flags.Flashback = true;

        // Status lags the line; on an out-lap from the garage the lap timer stays at zero, so count updates too.
        if (car.CurrentLapMs > LapRules.LapStartGraceMs || r.Updates > StatusGraceUpdates)
        {
            var f = r.Flags;
            if (car.PitStatus != 0 || car.DriverStatus == 0) f.Pit = true;
            if (car.DriverStatus == 3) f.Out = true;
            if (car.DriverStatus == 2) f.In = true;
            if (car.CurrentLapInvalid) f.Invalid = true;
        }
        if (car.FiaFlag == 3) r.Flags.Yellow = true;
        if (car.FiaFlag == 2) r.Flags.Blue = true;
        if (session.SafetyCar is > 0 and < 4 && (r.Flags.SafetyCar == 0 || session.SafetyCar == 1)) r.Flags.SafetyCar = session.SafetyCar;

        if (car.LapDistance < 0) return;
        Sample? lastSample = r.Current.Count > 0 ? r.Current[^1] : null;
        if (lastSample is { } ls && car.LapDistance < ls.D - 50)
        {
            // Flashback / rewind: drop samples past the new position.
            var keep = r.Current.FindLastIndex(s => s.D <= car.LapDistance) + 1;
            r.Current.Truncate(keep);
            var keepDetail = r.Detail.FindLastIndex(f => f.D <= car.LapDistance) + 1;
            r.Detail.Truncate(keepDetail);
            r.CurrentChangedFrom = Math.Min(r.CurrentChangedFrom, keep);
            // Recording by frame, the game says when it was a flashback.
            if (flashback is null) r.Flags.Flashback = true;
            lastSample = keep > 0 ? r.Current[^1] : null;
        }
        if (lastSample is null || car.LapDistance > lastSample.Value.D)
        {
            r.Current.Add(new Sample(car.LapDistance, car.CurrentLapMs, car.Speed, car.Throttle, car.Brake, car.Gear, car.ErsStoreJ, car.ErsDeployMode,
                car.Steer, car.Rpm, car.GLat, car.GLon, car.SlipFront, car.SlipRear,
                car.Position, car.IntervalMs, car.AheadM, car.X, car.Y, car.Z,
                car.OvertakeActive, car.AeroMode));
        }
        if (detail is { } frame && (r.Detail.Count == 0 || frame.D > r.Detail[^1].D)) r.Detail.Add(frame);
    }

    /// <summary>
    /// Archives your lap in progress as a partial lap, e.g. when the session ends, so the
    /// last stretch you drove isn't lost.
    /// </summary>
    public void ArchiveLapInProgress(int carIdx)
    {
        if (!_recorders.TryGetValue(carIdx, out var r) || r.Prev is not { } prev || r.LastCar is not { } car || r.LastSession is not { } session) return;
        if (r.Current.Count > 20) Archive(r, prev, car, session, unfinished: true);
        r.Current.Clear();
        r.Detail = new LapBuffer<FrameSample>(_framePool);
        r.CurrentChangedFrom = 0;
        r.Prev = null;
        r.Flags = new LapFlags(fromLine: false);
    }

    private void Archive(CarRecorder r, LapPosition prev, CarRow car, SessionInfo session, bool unfinished = false)
    {
        var f = r.Flags;
        // Crossing the line normally increments the lap; a timer reset without it follows the pits.
        var finished = !unfinished && car.Lap == prev.Lap + 1;
        var kind = f.Out ? LapKind.Out
            : f.In ? LapKind.In
            : f.Pit ? LapKind.Pit
            : !f.FromLine || unfinished ? LapKind.Partial
            : f.Invalid || f.Flashback || !finished || r.Current[0].D >= 200 ? LapKind.Invalid
            : LapKind.Timed;
        var id = ++_lapSeq;
        var timeMs = finished ? car.LastLapMs : Math.Round(prev.T);
        var newBest = kind == LapKind.Timed && timeMs > 0 && (r.Best is null || timeMs < r.Best.TimeMs);
        // Other drivers only keep their fastest lap: don't summarise one that is dropped anyway.
        if (!car.IsPlayer && !newBest) return;

        var lap = LapSummary.Summarise(r.Current, new LapContext
        {
            Id = id,
            CarIdx = car.Idx,
            Number = prev.Lap,
            Kind = kind,
            TimeMs = timeMs,
            TrackLength = session.TrackLength,
            Sector2Start = session.Sector2Start,
            Sector3Start = session.Sector3Start,
            Finished = finished,
            GameSector1Ms = r.GameS1,
            GameSector2Ms = r.GameS2,
            // The mini-sector timer has already moved this lap's times to "last".
            Minis = [.. minis.Last(car.Idx)],
            FuelStartKg = r.FuelStartKg,
            FuelEndKg = car.FuelKg,
            WearStartPct = r.WearStartPct,
            WearEndPct = car.TyreWearAvg,
            Compound = car.Compound,
            TyreAge = car.TyreAge,
            // Set when this lap's trap pass is the car's fastest so far.
            SpeedTrapKmh = car.SpeedTrapLap == prev.Lap && car.SpeedTrapKmh > 0 ? car.SpeedTrapKmh : null,
            SafetyCar = f.SafetyCar,
            // The counters only rise; a lower value means they were reset (new session).
            Warnings = r.WarningsStart is { } w ? Math.Max(0, car.TotalWarnings - w.All) : null,
            TrackLimitWarnings = r.WarningsStart is { } w2 ? Math.Max(0, car.CornerCuttingWarnings - w2.TrackLimits) : null,
            Flashback = f.Flashback,
            YellowFlag = f.Yellow,
            BlueFlag = f.Blue,
            WearStart = r.WearStart,
            WearEnd = car.TyreWear.Count == 4 ? car.TyreWear : null,
            TyreDamageEnd = car.TyreDamage.Count == 4 ? car.TyreDamage : null,
            BlistersEnd = car.TyreBlisters.Count == 4 ? car.TyreBlisters : null,
        }) with
        {
            Setup = car.IsPlayer ? r.Setup : null,
        };
        if (r.Detail.Count > 1)
        {
            var energy = LapDetail.Energy(r.Detail, session.TrackLength);
            lap = lap with
            {
                // The game's own counters, as in the energy per mini sector, so the two add up. The
                // battery level alone misses energy deployed and harvested in the same stretch.
                Stats = energy is null ? lap.Stats : lap.Stats with
                {
                    DeployedJ = energy.Sum(e => e.DeployedJ),
                    HarvestedJ = energy.Sum(e => e.HarvestedJ),
                },
                Wheels = LapDetail.Wheels(r.Detail),
                Energy = energy,
                Coasts = LapDetail.Coasts(r.Detail),
                ErsActions = LapDetail.ErsActions(r.Detail),
                Changes = LapDetail.Changes(r.Detail),
            };
        }

        if (newBest)
        {
            r.Best = lap;
            if (!car.IsPlayer)
            {
                _changedBests[car.Idx] = lap;
                if (r.Detail.Count > 0) _bestDetails[car.Idx] = (lap.Id, TakeDetail(r));
            }
        }
        if (!car.IsPlayer) return;

        _laps.Add(lap);
        _addedLaps.Add(lap);
        if (r.Detail.Count > 0) _details[lap.Id] = TakeDetail(r);
        if (_laps.Count > MaxLaps)
        {
            var drop = _laps.FindIndex(l => l.Id != r.Best?.Id);
            _removedLapIds.Add(_laps[drop].Id);
            _details.Remove(_laps[drop].Id);
            _laps.RemoveAt(drop);
        }
        if (_details.Count > MaxDetailLaps)
        {
            var oldest = _details.Keys.Where(id => id != r.Best?.Id).Min();
            _details.Remove(oldest);
        }
    }

    /// <summary>
    /// Hands the lap's frames over to be kept, as they are: they are never changed again,
    /// so exports can read them outside the lock. The car records on into a new buffer.
    /// </summary>
    private LapBuffer<FrameSample> TakeDetail(CarRecorder r)
    {
        var frames = r.Detail;
        r.Detail = new LapBuffer<FrameSample>(_framePool);
        return frames;
    }

    /// <summary>Samples of the car's current lap changed since the last call, as (first changed index, samples from there).</summary>
    public (int From, List<Sample> Samples) TakeCurrentChanges(int carIdx)
    {
        if (!_recorders.TryGetValue(carIdx, out var r)) return (0, []);
        var from = Math.Min(r.CurrentChangedFrom, r.Current.Count);
        r.CurrentChangedFrom = r.Current.Count;
        return (from, r.Current.CopyFrom(from));
    }

    public (List<Lap> Added, List<int> RemovedIds, List<Lap> ChangedBests) TakeArchiveChanges()
    {
        var result = (_addedLaps.ToList(), _removedLapIds.ToList(), _changedBests.Values.ToList());
        _addedLaps.Clear();
        _removedLapIds.Clear();
        _changedBests.Clear();
        return result;
    }
}
