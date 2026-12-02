using Microsoft.Extensions.Options;
using PitWall.Core.Live;
using PitWall.Server.Configuration;
using PitWall.Server.Realtime;
using PitWall.Server.Recording;

namespace PitWall.Server.Ingestion;

/// <summary>Feeds packets from the configured source into the hub, recording them if asked to.</summary>
public sealed class PacketIngestionService(
    IPacketSource source,
    TelemetryHub hub,
    IOptions<PitWallOptions> options,
    TimeProvider time,
    ILogger<PacketIngestionService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        using var recorder = o.RecordPath is { Length: > 0 } path ? new PacketRecorder(path, time) : null;
        if (recorder is not null) logger.Recording(recorder.Path);
        using var auto = o.Source == TelemetrySource.Udp && o.AutoRecordDir is { Length: > 0 } dir
            ? new RollingRecorder(dir, o.AutoRecordMaxMb * 1024L * 1024, time)
            : null;
        if (auto is not null) logger.AutoRecording(o.AutoRecordDir!, o.AutoRecordMaxMb);

        try
        {
            await source.RunAsync(packet =>
            {
                hub.Ingest(packet);
                recorder?.Write(packet);
                auto?.Write(packet);
            }, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }
}
