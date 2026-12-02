using Microsoft.Extensions.Options;
using PitWall.Core.Live;
using PitWall.Server.Configuration;
using PitWall.Server.Ingestion;
using PitWall.Server.Export;
using PitWall.Server.Realtime;
using PitWall.Server.Storage;

namespace PitWall.Server;

public static class PitWallServiceCollectionExtensions
{
    public static IServiceCollection AddPitWall(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<PitWallOptions>()
            .Bind(configuration.GetSection(PitWallOptions.Section))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<LapLibrary>();
        services.AddSingleton<TelemetryHub>();
        services.AddSingleton<IPacketSource>(sp => sp.GetRequiredService<IOptions<PitWallOptions>>().Value.Source switch
        {
            TelemetrySource.Sim => ActivatorUtilities.CreateInstance<SimulatorPacketSource>(sp),
            TelemetrySource.Replay => ActivatorUtilities.CreateInstance<ReplayPacketSource>(sp),
            _ => ActivatorUtilities.CreateInstance<UdpPacketSource>(sp),
        });
        services.AddHostedService<PacketIngestionService>();
        services.AddHostedService<BroadcastService>();
        services.AddHealthChecks();
        return services;
    }

    /// <summary>The dashboard WebSocket: a history message, then a tick message per broadcast.</summary>
    public static IEndpointConventionBuilder MapDashboardSocket(this IEndpointRouteBuilder endpoints, string pattern) =>
        endpoints.Map(pattern, async (HttpContext context, TelemetryHub hub, IHostApplicationLifetime lifetime) =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            var client = hub.Connect();
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, lifetime.ApplicationStopping);
                await client.RunAsync(socket, cts.Token);
            }
            finally
            {
                hub.Disconnect(client);
            }
        });

    /// <summary>Session data for the export that the dashboard does not receive live.</summary>
    public static RouteGroupBuilder MapSessionExport(this IEndpointRouteBuilder endpoints, string prefix)
    {
        var group = endpoints.MapGroup(prefix);
        // Every car's laps and stints, the final classification and every event, as JSON;
        // ?session=<uid> picks a session that has just ended.
        group.MapGet("/field", (TelemetryHub hub, ILogger<TelemetryHub> logger, string? session) =>
        {
            if (hub.Field(session) is { } field) return Results.Json(field, ServerMessageJsonContext.Default.SessionField);
            logger.ExportSessionUnknown(session ?? "(current)");
            return Results.NotFound();
        });
        // The session before this one: its laps and last snapshot, so the dashboard can export it.
        group.MapGet("/previous", (TelemetryHub hub) =>
            hub.PreviousSession() is { } previous
                ? Results.Json(previous, ServerMessageJsonContext.Default.PreviousSession)
                : Results.NotFound());
        // Your laps at the game's full rate (?session=<uid> for the previous session);
        // can be tens of megabytes, so it streams.
        group.MapGet("/frames.csv", async (HttpContext context, TelemetryHub hub, string? session) =>
        {
            await WriteLinesAsync(context, FramesCsv.Lines(hub.Frames(session), yours: hub.YourLapLabels(session)));
        });
        // Every other driver's fastest lap at the game's full rate, with a driver column.
        group.MapGet("/field_frames.csv", async (HttpContext context, TelemetryHub hub, string? session) =>
        {
            var (laps, labels) = hub.FieldFrames(session);
            await WriteLinesAsync(context, FramesCsv.Lines(laps, labels));
        });
        // The corners found on your fastest lap, and how every lap took each of them.
        group.MapGet("/corners.csv", (HttpContext context, TelemetryHub hub, string? session) =>
            WriteLinesAsync(context, CornersCsv.Build(hub.Corners(session)).Corners));
        // Each corner over your timed laps: best, consistency and the theoretical best lap.
        group.MapGet("/corner_summary.csv", (HttpContext context, TelemetryHub hub, string? session) =>
            WriteLinesAsync(context, CornersCsv.Build(hub.Corners(session)).Summary));
        return group;
    }

    private static async Task WriteLinesAsync(HttpContext context, IEnumerable<string> lines)
    {
        context.Response.ContentType = "text/csv; charset=utf-8";
        await using var writer = new StreamWriter(context.Response.Body, new System.Text.UTF8Encoding(false), 64 * 1024);
        foreach (var line in lines)
        {
            await writer.WriteAsync(line.AsMemory(), context.RequestAborted);
            await writer.WriteAsync("\n".AsMemory(), context.RequestAborted);
        }
    }
}
