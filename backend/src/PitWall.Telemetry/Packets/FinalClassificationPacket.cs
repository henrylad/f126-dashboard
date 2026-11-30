using System.Runtime.InteropServices;

namespace PitWall.Telemetry.Packets;

/// <summary>The final result of every car, sent once at the end of a session (packet id 8).</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct FinalClassificationPacket : IPacket
{
    public PacketHeader Header;
    public byte NumCars;
    public CarArray<FinalClassificationData> Cars;

    readonly PacketHeader IPacket.Header => Header;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct FinalClassificationData
{
    public byte Position;
    public byte NumLaps;
    public byte GridPosition;
    public byte Points;
    public byte NumPitStops;
    /// <summary>0 invalid, 1 inactive, 2 active, 3 finished, 4 DNF, 5 DSQ, 6 not classified, 7 retired.</summary>
    public byte ResultStatus;
    /// <summary>0 invalid, 1 retired, 2 finished, 3 terminal damage, 4 inactive, 5 not enough laps, 6 black flagged, 7 red flagged, 8 mechanical failure, 9 session skipped, 10 session simulated.</summary>
    public byte ResultReason;
    public uint BestLapTimeInMs;
    /// <summary>Seconds, without penalties.</summary>
    public double TotalRaceTime;
    /// <summary>Seconds.</summary>
    public byte PenaltiesTime;
    public byte NumPenalties;
    public byte NumTyreStints;
    public FixedArray8<byte> TyreStintsActual;
    public FixedArray8<byte> TyreStintsVisual;
    public FixedArray8<byte> TyreStintsEndLaps;
}
