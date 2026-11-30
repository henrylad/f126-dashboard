using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using PitWall.Telemetry.Packets;

namespace PitWall.Telemetry;

public enum DecodeStatus
{
    Ok,
    /// <summary>Shorter than its header or than the layout for its packet id.</summary>
    TooShort,
    /// <summary>Not <see cref="PacketFormat.Version"/>, e.g. the game is set to the 2025 format.</summary>
    WrongFormat,
    /// <summary>A valid packet this library has no layout for (lobby, time trial, ...).</summary>
    Unhandled,
}

/// <param name="Packet">The decoded packet when <paramref name="Status"/> is <see cref="DecodeStatus.Ok"/>.</param>
public readonly record struct DecodeResult(DecodeStatus Status, PacketHeader Header, IPacket? Packet);

/// <summary>
/// Reads and writes whole packets. The packet structs match the wire layout byte
/// for byte, so a packet is a single little-endian memory copy either way.
/// </summary>
public static class PacketCodec
{
    public static readonly int HeaderSize = Unsafe.SizeOf<PacketHeader>();

    static PacketCodec()
    {
        if (!BitConverter.IsLittleEndian)
            throw new PlatformNotSupportedException("The F1 telemetry format is little-endian; big-endian hosts are not supported.");
    }

    public static DecodeResult Decode(ReadOnlySpan<byte> data)
    {
        var status = Peek(data, out var header);
        if (status != DecodeStatus.Ok) return new(status, header, null);

        IPacket? packet = header.PacketId switch
        {
            PacketId.Motion => Read<MotionPacket>(data),
            PacketId.Session => Read<SessionPacket>(data),
            PacketId.LapData => Read<LapDataPacket>(data),
            PacketId.Event => Read<EventPacket>(data),
            PacketId.Participants => Read<ParticipantsPacket>(data),
            PacketId.CarSetups => Read<CarSetupsPacket>(data),
            PacketId.CarTelemetry => Read<CarTelemetryPacket>(data),
            PacketId.CarStatus => Read<CarStatusPacket>(data),
            PacketId.FinalClassification => Read<FinalClassificationPacket>(data),
            PacketId.CarDamage => Read<CarDamagePacket>(data),
            PacketId.SessionHistory => Read<SessionHistoryPacket>(data),
            PacketId.TyreSets => Read<TyreSetsPacket>(data),
            PacketId.ExtendedMotion => Read<MotionExPacket>(data),
            PacketId.LapPositions => Read<LapPositionsPacket>(data),
            PacketId.CarTelemetry2 => Read<CarTelemetry2Packet>(data),
            _ => null,
        };
        return new(DecodeStatus.Ok, header, packet);
    }

    /// <summary>
    /// Reads the header and checks that a whole packet with a known layout follows,
    /// without reading it: <see cref="Read{T}"/> then reads it straight into its struct.
    /// Unlike <see cref="Decode"/> this never boxes the packet.
    /// </summary>
    public static DecodeStatus Peek(ReadOnlySpan<byte> data, out PacketHeader header)
    {
        header = default;
        if (data.Length < HeaderSize) return DecodeStatus.TooShort;

        header = MemoryMarshal.Read<PacketHeader>(data);
        if (header.PacketFormat != PacketFormat.Version) return DecodeStatus.WrongFormat;

        var size = LayoutSize(header.PacketId);
        if (size == 0) return DecodeStatus.Unhandled;
        return data.Length < size ? DecodeStatus.TooShort : DecodeStatus.Ok;
    }

    /// <summary>Reads a packet that <see cref="Peek"/> accepted.</summary>
    public static T Read<T>(ReadOnlySpan<byte> data) where T : unmanaged, IPacket => MemoryMarshal.Read<T>(data);

    /// <summary>Bytes in the layout for a packet id; 0 for ids this library has no layout for.</summary>
    public static int LayoutSize(PacketId id) => id switch
    {
        PacketId.Motion => Unsafe.SizeOf<MotionPacket>(),
        PacketId.Session => Unsafe.SizeOf<SessionPacket>(),
        PacketId.LapData => Unsafe.SizeOf<LapDataPacket>(),
        PacketId.Event => Unsafe.SizeOf<EventPacket>(),
        PacketId.Participants => Unsafe.SizeOf<ParticipantsPacket>(),
        PacketId.CarSetups => Unsafe.SizeOf<CarSetupsPacket>(),
        PacketId.CarTelemetry => Unsafe.SizeOf<CarTelemetryPacket>(),
        PacketId.CarStatus => Unsafe.SizeOf<CarStatusPacket>(),
        PacketId.FinalClassification => Unsafe.SizeOf<FinalClassificationPacket>(),
        PacketId.CarDamage => Unsafe.SizeOf<CarDamagePacket>(),
        PacketId.SessionHistory => Unsafe.SizeOf<SessionHistoryPacket>(),
        PacketId.TyreSets => Unsafe.SizeOf<TyreSetsPacket>(),
        PacketId.ExtendedMotion => Unsafe.SizeOf<MotionExPacket>(),
        PacketId.LapPositions => Unsafe.SizeOf<LapPositionsPacket>(),
        PacketId.CarTelemetry2 => Unsafe.SizeOf<CarTelemetry2Packet>(),
        _ => 0,
    };

    public static byte[] Encode<T>(in T packet) where T : unmanaged, IPacket =>
        MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in packet)).ToArray();

    public static int SizeOf<T>() where T : unmanaged, IPacket => Unsafe.SizeOf<T>();
}
