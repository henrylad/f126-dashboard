using System.Text.Json;
using System.Text.Json.Serialization;
using PitWall.Core.Laps;
using PitWall.Core.Live;

namespace PitWall.Server.Realtime;

// Messages sent over the dashboard WebSocket; mirrored in frontend/src/api/types.ts.

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(HistoryMessage), "history")]
[JsonDerivedType(typeof(TickMessage), "tick")]
public abstract record ServerMessage;

/// <summary>Full lap history: sent on connect and whenever a new session starts.</summary>
/// <param name="Held">
/// The last snapshot with a session and your car, of the session the lap history belongs
/// to. After a session ends the live snapshot has neither, so a dashboard that connects
/// then still has something to show and export.
/// </param>
/// <param name="Previous">The session before this one, while its laps can still be exported.</param>
public sealed record HistoryMessage(LapHistory Laps, Snapshot? Held = null, PreviousSessionInfo? Previous = null) : ServerMessage;

/// <summary>What the dashboard needs to offer the previous session for export.</summary>
public sealed record PreviousSessionInfo(string SessionUid, int TrackId, int SessionType, int Laps);

/// <summary>The previous session's laps and its last full snapshot (GET /api/session/previous).</summary>
public sealed record PreviousSession(LapHistory Laps, Snapshot Held);

/// <summary>The live snapshot plus what changed in the lap history, ~30 times a second.</summary>
/// <param name="Kept">
/// Parts of the snapshot left out because they are the same as when last sent
/// ("session", "events", "player.setup", "player.tyreSets"): the dashboard keeps using
/// what it got then. They change a few times a minute but are a fifth of a tick.
/// </param>
public sealed record TickMessage(
    Snapshot Snapshot,
    LapDelta Laps,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Kept = null) : ServerMessage;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    Converters = [typeof(FloatPrecisionDoubleConverter)])]
[JsonSerializable(typeof(ServerMessage))]
[JsonSerializable(typeof(Lap))]
[JsonSerializable(typeof(SessionField))]
[JsonSerializable(typeof(PreviousSession))]
internal sealed partial class ServerMessageJsonContext : JsonSerializerContext
{
    public static byte[] Serialize(ServerMessage message) => JsonSerializer.SerializeToUtf8Bytes(message, Default.ServerMessage);
}
