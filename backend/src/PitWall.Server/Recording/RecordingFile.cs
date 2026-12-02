using System.Buffers.Binary;
using System.IO.Compression;

namespace PitWall.Server.Recording;

/// <summary>A packet and when it arrived, in ms since the recording started.</summary>
public readonly record struct RecordedPacket(double AtMs, byte[] Data);

/// <summary>
/// Raw packet recordings (*.f1rec, or gzip-compressed *.f1rec.gz). Each packet is stored
/// as [f64 ms since start][u32 length][bytes], little-endian.
/// </summary>
public static class RecordingFile
{
    private const int EntryHeaderSize = 12;

    /// <summary>No packet is anywhere near this big; a larger length means a damaged file.</summary>
    private const int MaxEntryBytes = 64 * 1024;

    public static bool IsCompressed(string path) => path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase);

    public static async Task<List<RecordedPacket>> ReadAllAsync(string path, CancellationToken ct)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, useAsync: true);
        await using Stream stream = IsCompressed(path) ? new GZipStream(file, CompressionMode.Decompress) : file;
        var packets = new List<RecordedPacket>();
        var header = new byte[EntryHeaderSize];
        while (true)
        {
            try
            {
                if (!await ReadFullyAsync(stream, header, ct)) break;
                var at = BinaryPrimitives.ReadDoubleLittleEndian(header);
                var length = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8));
                if (length > MaxEntryBytes) break;
                var data = new byte[length];
                if (!await ReadFullyAsync(stream, data, ct)) break; // truncated last entry
                packets.Add(new RecordedPacket(at, data));
            }
            catch (InvalidDataException)
            {
                // A compressed recording cut off mid-block (the server stopped): keep what came before.
                break;
            }
        }
        return packets;
    }

    /// <returns>False when the stream ended before the buffer was full.</returns>
    private static async Task<bool> ReadFullyAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), ct);
            if (n == 0) return false;
            read += n;
        }
        return true;
    }

    public static void WriteEntry(Stream stream, double atMs, ReadOnlySpan<byte> packet)
    {
        Span<byte> header = stackalloc byte[EntryHeaderSize];
        BinaryPrimitives.WriteDoubleLittleEndian(header, atMs);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], (uint)packet.Length);
        stream.Write(header);
        stream.Write(packet);
    }
}

/// <summary>Appends every packet it is given to a recording file.</summary>
public sealed class PacketRecorder(string path, TimeProvider time) : IDisposable
{
    private readonly FileStream _file = new(path, FileMode.Create, FileAccess.Write, FileShare.Read);
    private readonly long _start = time.GetTimestamp();

    public string Path => path;

    public void Write(ReadOnlySpan<byte> packet) =>
        RecordingFile.WriteEntry(_file, time.GetElapsedTime(_start).TotalMilliseconds, packet);

    public void Dispose() => _file.Dispose();
}

/// <summary>
/// Keeps the latest game sessions as compressed recordings, so whatever went wrong in one
/// can be played back afterwards (--replay). A new file starts when packets resume after a
/// pause (the game was closed or left in the menus); the oldest files go once all of them
/// together exceed the size limit.
/// </summary>
public sealed class RollingRecorder : IDisposable
{
    /// <summary>A pause this long without packets ends a recording.</summary>
    public static readonly TimeSpan NewFileAfter = TimeSpan.FromMinutes(2);

    /// <summary>Written out at least this often, so a server that stops loses only seconds.</summary>
    private static readonly TimeSpan FlushEvery = TimeSpan.FromSeconds(5);

    private readonly string _dir;
    private readonly long _maxBytes;
    private readonly TimeProvider _time;
    private FileStream? _file;
    private GZipStream? _zip;
    private long _start, _last, _flushed;

    public RollingRecorder(string dir, long maxBytes, TimeProvider time)
    {
        _dir = dir;
        _maxBytes = maxBytes;
        _time = time;
        Directory.CreateDirectory(dir);
    }

    /// <summary>The file being written, if any.</summary>
    public string? Path => _file?.Name;

    public void Write(ReadOnlySpan<byte> packet)
    {
        var now = _time.GetTimestamp();
        if (_zip is null || _time.GetElapsedTime(_last, now) > NewFileAfter) Start(now);
        _last = now;
        RecordingFile.WriteEntry(_zip!, _time.GetElapsedTime(_start, now).TotalMilliseconds, packet);
        if (_time.GetElapsedTime(_flushed, now) > FlushEvery)
        {
            _zip!.Flush();
            _flushed = now;
        }
    }

    private void Start(long now)
    {
        Close();
        Prune();
        var name = $"{_time.GetLocalNow():yyyy-MM-dd_HH-mm-ss}.f1rec.gz";
        _file = new FileStream(System.IO.Path.Combine(_dir, name), FileMode.Create, FileAccess.Write, FileShare.Read);
        _zip = new GZipStream(_file, CompressionLevel.Fastest);
        _start = _flushed = now;
    }

    /// <summary>Deletes the oldest recordings until the rest fit in the size limit.</summary>
    private void Prune()
    {
        var files = new DirectoryInfo(_dir).GetFiles("*.f1rec.gz").OrderByDescending(f => f.Name).ToList();
        long total = 0;
        foreach (var f in files)
        {
            total += f.Length;
            if (total > _maxBytes) f.Delete();
        }
    }

    private void Close()
    {
        _zip?.Dispose();
        _file?.Dispose();
        _zip = null;
        _file = null;
    }

    public void Dispose() => Close();
}
