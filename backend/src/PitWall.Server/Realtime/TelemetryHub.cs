using Microsoft.Extensions.Options;
using PitWall.Core.Laps;
using PitWall.Core.Live;
using PitWall.Server.Configuration;
using PitWall.Server.Export;
using PitWall.Server.Storage;
using PitWall.Telemetry;

namespace PitWall.Server.Realtime;

/// <summary>
/// Owns the live session state and the connected dashboards. Packets arrive on the
/// ingestion thread and ticks on the broadcast timer, so every access goes through
/// one lock. Messages are queued to clients under the same lock, which keeps each
/// client's history and deltas in order.
/// </summary>
public sealed class TelemetryHub(IOptions<PitWallOptions> options, TimeProvider time, LapLibrary library, ILogger<TelemetryHub> logger)
{
    /// <summary>
    /// With no dashboard open, only every this many ticks runs: it keeps the lap library
    /// and the held snapshot current, which three times a second does as well. Laps are
    /// recorded from the game's frames either way.
    /// </summary>
    private const int IdleTickEvery = 10;

    private readonly Lock _gate = new();
    private int _idleTicks;
    private readonly TelemetryAggregator _aggregator = new(options.Value.Source, time);
    private readonly LapTracker _laps = new();
    private readonly List<DashboardClient> _clients = [];
    private int _sentGeneration;
    /// <summary>Your fastest laps on this track from earlier sessions.</summary>
    private IReadOnlyList<Lap> _saved = [];
    /// <summary>The last snapshot with a session and your car, of the lap history's session.</summary>
    private Snapshot? _held;
    /// <summary>The same for the previous session, while the lap tracker still has its laps.</summary>
    private Snapshot? _previousHeld;
    /// <summary>The rarely changing parts of the snapshot as last sent to the dashboards.</summary>
    private SessionInfo? _sentSession;
    private IReadOnlyList<FeedEvent>? _sentEvents;
    private SetupInfo? _sentSetup;
    private TyreSetsInfo? _sentTyreSets;

    /// <summary>
    /// Folds in one packet. A packet that fails is logged and skipped: one bad packet or
    /// lap must never stop the server, which would lose the whole session.
    /// </summary>
    public void Ingest(ReadOnlySpan<byte> packet)
    {
        lock (_gate)
        {
            GameFrame? frame;
            var session = _aggregator.SessionUid;
            try
            {
                frame = _aggregator.Ingest(packet);
                if (_aggregator.SessionUid != session && PacketCodec.Peek(packet, out var header) == DecodeStatus.Ok)
                    logger.SessionChanged(session, _aggregator.SessionUid, header.PacketId, header.SessionTime);
            }
#pragma warning disable CA1031 // Logged; the next packet goes on as normal.
            catch (Exception e)
#pragma warning restore CA1031
            {
                ReportIngestFailure(e, "the aggregator");
                return;
            }
            if (frame is null) return;
            try
            {
                // Every car is recorded at the game's full rate, frame by frame.
                _laps.RecordFrame(frame);
            }
#pragma warning disable CA1031 // Logged; the laps in progress start over.
            catch (Exception e)
#pragma warning restore CA1031
            {
                ReportIngestFailure(e, "the lap tracker");
                // A lap half recorded when it failed can't be trusted: start every car's lap over.
                _laps.RestartLapsInProgress();
            }
        }
    }

    /// <summary>How often the same failure is logged at most; a failure that repeats every packet would flood the log.</summary>
    private static readonly TimeSpan FailureReportEvery = TimeSpan.FromMinutes(1);
    private readonly Dictionary<string, (long At, int Suppressed)> _failures = [];

    private void ReportIngestFailure(Exception e, string stage)
    {
        var site = $"{stage}|{e.GetType().FullName}|{e.TargetSite}";
        var now = time.GetTimestamp();
        if (_failures.TryGetValue(site, out var last) && time.GetElapsedTime(last.At, now) < FailureReportEvery)
        {
            _failures[site] = (last.At, last.Suppressed + 1);
            return;
        }
        _failures[site] = (now, 0);
        logger.IngestFailed(e, stage, last.Suppressed);
    }

    /// <summary>Takes a snapshot, updates the lap history and sends both to every dashboard.</summary>
    public void Tick()
    {
        lock (_gate)
        {
            if (_clients.Count == 0 && _laps.RecordsByFrame && ++_idleTicks % IdleTickEvery != 0) return;
            var snapshot = _aggregator.Snapshot();
            _laps.Update(snapshot);
            var heldUid = _held?.Session?.Uid;
            if (heldUid is not null && heldUid != _laps.SessionUid)
            {
                // The lap history moved on to a new session: the held one is now the previous session.
                if (heldUid == _laps.PreviousSessionUid) _previousHeld = _held;
                _held = null;
            }
            if (snapshot.Session is { } live && snapshot.Player is not null && live.Uid == _laps.SessionUid) _held = snapshot;
            if (_laps.Generation != _sentGeneration)
            {
                // New session: everyone starts over from a fresh history.
                _sentGeneration = _laps.Generation;
                _saved = snapshot.Session is { } s ? library.Fastest(s) : [];
                if (_saved.Count > 0) logger.SavedLapsLoaded(_saved.Count, snapshot.Session!.TrackId);
                if (_clients.Count > 0) Broadcast(HistoryMessage());
            }
            // Always taken, so pending changes don't pile up while nobody is watching.
            var delta = _laps.TakeDelta();
            if (snapshot.Session is { } session)
                foreach (var lap in delta.AddedLaps) library.Save(lap, session);
            if (_clients.Count > 0) Broadcast(TickMessage(snapshot, delta));
        }
    }

    /// <summary>
    /// The whole field's laps, stints, result and events of a session, copied under the
    /// lock: by default the session the lap history belongs to, which may have ended
    /// already. Null when that session is no longer known.
    /// </summary>
    public SessionField? Field(string? sessionUid = null)
    {
        lock (_gate)
        {
            return _aggregator.Field(sessionUid ?? _laps.SessionUid);
        }
    }

    /// <summary>
    /// Your laps that still have their full-rate frames, oldest first, of the session the
    /// lap history belongs to or of the previous one. The frames never change once
    /// archived, so they can be written out after the lock is released.
    /// </summary>
    public IReadOnlyList<(Lap Lap, IReadOnlyList<FrameSample> Frames)> Frames(string? sessionUid = null)
    {
        lock (_gate) return _laps.FramesOf(sessionUid ?? _laps.SessionUid);
    }

    /// <summary>Labels of your laps by lap id, as the export writes them ("L2", "L2b").</summary>
    public IReadOnlyDictionary<int, string> YourLapLabels(string? sessionUid = null)
    {
        lock (_gate) return DriverLabels.YourLapLabels(_laps.LapsOf(sessionUid ?? _laps.SessionUid).Mine.Select(l => l.Lap));
    }

    /// <summary>
    /// Other drivers' fastest laps with their full-rate frames, of the lap history's
    /// session or the previous one, and the names and lap labels of that session's cars.
    /// </summary>
    public (IReadOnlyList<(Lap Lap, IReadOnlyList<FrameSample> Frames)> Laps, DriverLabels Labels) FieldFrames(string? sessionUid = null)
    {
        lock (_gate)
        {
            var uid = sessionUid ?? _laps.SessionUid;
            return (_laps.FieldFramesOf(uid), LabelsLocked(uid));
        }
    }

    /// <summary>Everything the corner export needs for a session: the laps with their frames, the track length and the names.</summary>
    public CornersCsv.Input Corners(string? sessionUid = null)
    {
        lock (_gate)
        {
            var uid = sessionUid ?? _laps.SessionUid;
            var (mine, field) = _laps.LapsOf(uid);
            return new CornersCsv.Input(mine, field, HeldOf(uid)?.Session?.TrackLength ?? 0, LabelsLocked(uid));
        }
    }

    /// <summary>The last full snapshot of the lap history's session or of the previous one.</summary>
    private Snapshot? HeldOf(string uid) =>
        uid == _laps.SessionUid ? _held : _previousHeld?.Session?.Uid == uid ? _previousHeld : null;

    /// <summary>
    /// The session's cars as the dashboard names them in its part of the export: from the
    /// last snapshot, then from the session history (cars no longer running), else "Car n".
    /// </summary>
    private DriverLabels LabelsLocked(string uid)
    {
        var held = HeldOf(uid);
        var names = new Dictionary<int, string>();
        foreach (var car in held?.Cars ?? []) names[car.Idx] = car.Name;
        var history = uid == _laps.SessionUid ? _aggregator.SessionHistory() : _aggregator.Field(uid)?.History ?? [];
        foreach (var car in history) names.TryAdd(car.CarIdx, car.Driver);
        var playerIdx = held?.Player?.Idx ?? (uid == _laps.SessionUid ? _laps.PlayerIdx : -1);
        // The same cars the dashboard labels: every other driver with a fastest lap.
        return new DriverLabels(names, playerIdx, _laps.LapsOf(uid).Field.Select(l => l.Lap.CarIdx));
    }

    public DashboardClient Connect()
    {
        var client = new DashboardClient();
        int open;
        lock (_gate)
        {
            client.TrySend(ServerMessageJsonContext.Serialize(HistoryMessage()));
            _clients.Add(client);
            // The newcomer has none of the snapshot yet: the next tick sends all of it.
            _sentSession = null;
            _sentEvents = null;
            _sentSetup = null;
            _sentTyreSets = null;
            open = _clients.Count;
        }
        logger.DashboardConnected(open);
        return client;
    }

    public void Disconnect(DashboardClient client)
    {
        int open;
        lock (_gate)
        {
            _clients.Remove(client);
            open = _clients.Count;
        }
        logger.DashboardDisconnected(open);
    }

    /// <summary>
    /// A tick that leaves out the parts of the snapshot sent before and not changed
    /// since. The aggregator builds each of them once per packet, so unchanged means
    /// the very same object.
    /// </summary>
    private TickMessage TickMessage(Snapshot snapshot, LapDelta delta)
    {
        List<string>? kept = null;
        var wire = snapshot;
        if (snapshot.Session is { } session)
        {
            if (ReferenceEquals(session, _sentSession)) { (kept ??= []).Add("session"); wire = wire with { Session = null }; }
            else _sentSession = session;
        }
        if (ReferenceEquals(snapshot.Events, _sentEvents)) { (kept ??= []).Add("events"); wire = wire with { Events = [] }; }
        else _sentEvents = snapshot.Events;
        if (snapshot.Player is { } player)
        {
            var wirePlayer = player;
            if (player.Setup is { } setup)
            {
                if (ReferenceEquals(setup, _sentSetup)) { (kept ??= []).Add("player.setup"); wirePlayer = wirePlayer with { Setup = null }; }
                else _sentSetup = setup;
            }
            if (player.TyreSets is { } sets)
            {
                if (ReferenceEquals(sets, _sentTyreSets)) { (kept ??= []).Add("player.tyreSets"); wirePlayer = wirePlayer with { TyreSets = null }; }
                else _sentTyreSets = sets;
            }
            if (!ReferenceEquals(wirePlayer, player)) wire = wire with { Player = wirePlayer };
        }
        return new TickMessage(wire, delta, kept);
    }

    private LapHistory History() => _laps.History() with { SavedLaps = _saved };

    private HistoryMessage HistoryMessage()
    {
        var previous = PreviousSessionLocked();
        return new HistoryMessage(History(), _held, previous is { Held.Session: { } s } p
            ? new PreviousSessionInfo(p.Laps.SessionUid, s.TrackId, s.SessionType, p.Laps.Laps.Count)
            : null);
    }

    /// <summary>The previous session's laps and last full snapshot, for exporting it; null when there is none.</summary>
    public PreviousSession? PreviousSession()
    {
        lock (_gate) return PreviousSessionLocked();
    }

    private PreviousSession? PreviousSessionLocked() =>
        _laps.PreviousHistory() is { } h && _previousHeld is { } held && held.Session?.Uid == h.SessionUid ? new PreviousSession(h, held) : null;

    private void Broadcast(ServerMessage message)
    {
        var bytes = ServerMessageJsonContext.Serialize(message);
        foreach (var client in _clients)
        {
            // A client that can't keep up is closed; it reconnects and gets a fresh history.
            if (!client.TrySend(bytes)) logger.DashboardTooSlow();
        }
    }
}
