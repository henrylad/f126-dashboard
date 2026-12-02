using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Options;
using PitWall.Server.Configuration;
using PitWall.Server.Recording;
using PitWall.Simulator;

namespace PitWall.Server.Ingestion;

/// <summary>Handles one packet; its bytes are only valid during the call, as sources reuse one buffer.</summary>
public delegate void PacketHandler(ReadOnlySpan<byte> packet);

/// <summary>A stream of raw telemetry packets.</summary>
public interface IPacketSource
{
    /// <summary>Hands every packet to <paramref name="onPacket"/>, one at a time, until <paramref name="ct"/> fires.</summary>
    Task RunAsync(PacketHandler onPacket, CancellationToken ct);
}

/// <summary>Live packets from the game.</summary>
public sealed class UdpPacketSource(IOptions<PitWallOptions> options, ILogger<UdpPacketSource> logger) : IPacketSource
{
    /// <summary>Headroom for bursts (a 60 Hz game sends ~1 MB/s).</summary>
    private const int ReceiveBufferBytes = 4 * 1024 * 1024;

    /// <summary>Larger than any packet the game sends (the biggest are about 1.5 KB).</summary>
    private const int MaxPacketBytes = 4096;

    /// <summary>
    /// Receives on a thread of its own, blocking until each packet arrives. The game sends
    /// several hundred packets a second, and awaiting each one costs a wake-up of the
    /// socket engine and a thread-pool hop every time: about five times the CPU of a
    /// plain blocking receive.
    /// </summary>
    public Task RunAsync(PacketHandler onPacket, CancellationToken ct)
    {
        var endpoint = new IPEndPoint(IPAddress.Parse(options.Value.UdpHost), options.Value.UdpPort);
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socket.ReceiveBufferSize = ReceiveBufferBytes;
            socket.Bind(endpoint);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
        logger.ListeningForTelemetry(endpoint);

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                Receive(socket, onPacket, ct);
                done.TrySetResult();
            }
#pragma warning disable CA1031 // Handed to the awaiting ingestion service, which stops the server as before.
            catch (Exception e)
#pragma warning restore CA1031
            {
                done.TrySetException(e);
            }
            finally
            {
                socket.Dispose();
            }
        })
        { IsBackground = true, Name = "UDP telemetry" };
        thread.Start();
        return done.Task;
    }

    private void Receive(Socket socket, PacketHandler onPacket, CancellationToken ct)
    {
        // Closing the socket is what wakes a blocked receive when the server stops.
        using var stop = ct.Register(socket.Dispose);
        // Every packet lands in this one buffer, so receiving allocates nothing.
        var buffer = new byte[MaxPacketBytes];
        while (!ct.IsCancellationRequested)
        {
            int length;
            try
            {
                length = socket.Receive(buffer);
            }
            catch (Exception e) when (e is ObjectDisposedException or SocketException && ct.IsCancellationRequested)
            {
                return;
            }
            catch (SocketException e)
            {
                // E.g. a connection reset reported for an earlier datagram: the socket still works.
                logger.ReceiveFailed(e);
                // Should it keep failing, don't spin a core and flood the log.
                Thread.Sleep(100);
                continue;
            }
            onPacket(buffer.AsSpan(0, length));
        }
    }
}

/// <summary>Packets from the built-in race simulator, in real time.</summary>
public sealed class SimulatorPacketSource(TimeProvider time, ILogger<SimulatorPacketSource> logger) : IPacketSource
{
    public async Task RunAsync(PacketHandler onPacket, CancellationToken ct)
    {
        var sim = new RaceSimulator();
        logger.SimulatorRunning();
        foreach (var packet in sim.Start()) onPacket(packet);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1.0 / RaceSimulator.TickHz), time);
        while (await timer.WaitForNextTickAsync(ct))
        {
            foreach (var packet in sim.Tick()) onPacket(packet);
        }
    }
}

/// <summary>Packets from a recording, at their original pace, looping forever.</summary>
public sealed class ReplayPacketSource(IOptions<PitWallOptions> options, TimeProvider time, ILogger<ReplayPacketSource> logger) : IPacketSource
{
    public async Task RunAsync(PacketHandler onPacket, CancellationToken ct)
    {
        var path = options.Value.ReplayPath!;
        var packets = await RecordingFile.ReadAllAsync(path, ct);
        if (packets.Count == 0) throw new InvalidDataException($"No packets in {path}");
        logger.Replaying(packets.Count, path);

        while (!ct.IsCancellationRequested)
        {
            var start = time.GetTimestamp();
            foreach (var packet in packets)
            {
                var wait = TimeSpan.FromMilliseconds(packet.AtMs) - time.GetElapsedTime(start);
                if (wait > TimeSpan.Zero) await Task.Delay(wait, time, ct);
                onPacket(packet.Data);
            }
        }
    }
}
