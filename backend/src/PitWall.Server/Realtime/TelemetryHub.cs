using Microsoft.Extensions.Options;
using PitWall.Core.Laps;
using PitWall.Core.Live;
using PitWall.Server.Configuration;
using PitWall.Server.Storage;

namespace PitWall.Server.Realtime;

/// <summary>
/// Owns the live session state and the connected dashboards. Packets arrive on the
/// ingestion thread and ticks on the broadcast timer, so every access goes through
/// one lock. Messages are queued to clients under the same lock, which keeps each
/// client's history and deltas in order.
/// </summary>
public sealed class TelemetryHub(IOptions<PitWallOptions> options, TimeProvider time, LapLibrary library, ILogger<TelemetryHub> logger)
{
    private readonly Lock _gate = new();
    private readonly TelemetryAggregator _aggregator = new(options.Value.Source, time);
    private readonly LapTracker _laps = new();
    private readonly List<DashboardClient> _clients = [];
    private int _sentGeneration;
    /// <summary>Your fastest laps on this track from earlier sessions.</summary>
    private IReadOnlyList<Lap> _saved = [];

    public void Ingest(ReadOnlySpan<byte> packet)
    {
        lock (_gate)
        {
            // Your car is recorded at the game's full rate, every other car at the tick rate.
            if (_aggregator.Ingest(packet) is { } frame) _laps.RecordFrame(frame);
        }
    }

    /// <summary>Takes a snapshot, updates the lap history and sends both to every dashboard.</summary>
    public void Tick()
    {
        lock (_gate)
        {
            var snapshot = _aggregator.Snapshot();
            _laps.Update(snapshot);
            if (_laps.Generation != _sentGeneration)
            {
                // New session: everyone starts over from a fresh history.
                _sentGeneration = _laps.Generation;
                _saved = snapshot.Session is { } s ? library.Fastest(s) : [];
                if (_saved.Count > 0) logger.SavedLapsLoaded(_saved.Count, snapshot.Session!.TrackId);
                if (_clients.Count > 0) Broadcast(new HistoryMessage(History()));
            }
            // Always taken, so pending changes don't pile up while nobody is watching.
            var delta = _laps.TakeDelta();
            if (snapshot.Session is { } session)
                foreach (var lap in delta.AddedLaps) library.Save(lap, session);
            if (_clients.Count > 0) Broadcast(new TickMessage(snapshot, delta));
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

    /// <summary>Your laps that still have their full-rate frames, oldest first. The frames are never changed once archived.</summary>
    public IReadOnlyList<(Lap Lap, IReadOnlyList<FrameSample> Frames)> Frames()
    {
        var result = new List<(Lap, IReadOnlyList<FrameSample>)>();
        lock (_gate)
        {
            foreach (var lap in _laps.Laps)
                if (_laps.Detail(lap.Id) is { } frames) result.Add((lap, frames));
        }
        return result;
    }

    public DashboardClient Connect()
    {
        var client = new DashboardClient();
        int open;
        lock (_gate)
        {
            client.TrySend(ServerMessageJsonContext.Serialize(new HistoryMessage(History())));
            _clients.Add(client);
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

    private LapHistory History() => _laps.History() with { SavedLaps = _saved };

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
