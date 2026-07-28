using System.Globalization;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using VideoMaker.Infrastructure.DB;
using VideoMaker.Infrastructure.Realtime;

namespace VideoMaker.Web;

public static class ProjectEventEndpoints
{
    private static readonly TimeSpan HeartbeatInterval =
        TimeSpan.FromSeconds(15);

    public static IEndpointRouteBuilder MapProjectEventStream(
        this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(
                "/api/projects/{projectId:guid}/events",
                StreamProjectEventsAsync)
            .WithName("StreamProjectEvents");
        return endpoints;
    }

    private static async Task StreamProjectEventsAsync(
        Guid projectId,
        HttpContext context,
        VideoMakerDbContext db,
        ProjectChangeHub hub,
        CancellationToken cancellationToken)
    {
        var projectExists = await db.Projects
            .AsNoTracking()
            .AnyAsync(project => project.Id == projectId, cancellationToken);
        if (!projectExists)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await using var subscription = hub.Subscribe(projectId);
        var response = context.Response;
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache, no-store";
        response.Headers["X-Accel-Buffering"] = "no";
        await response.StartAsync(cancellationToken);

        try
        {
            // A sincronização inicial também cobre mudanças confirmadas entre
            // o carregamento da página e a abertura da conexão SSE.
            await WriteWorkspaceEventAsync(
                response,
                hub.CurrentSequence,
                cancellationToken);

            while (!cancellationToken.IsCancellationRequested)
            {
                using var readCancellation =
                    CancellationTokenSource.CreateLinkedTokenSource(
                        cancellationToken);
                var readTask = subscription.Reader
                    .ReadAsync(readCancellation.Token)
                    .AsTask();
                var heartbeatTask = Task.Delay(
                    HeartbeatInterval,
                    cancellationToken);
                var completedTask = await Task.WhenAny(
                    readTask,
                    heartbeatTask);

                if (completedTask == readTask)
                {
                    var sequence = await readTask;
                    while (subscription.Reader.TryRead(out var newerSequence))
                    {
                        sequence = newerSequence;
                    }

                    await WriteWorkspaceEventAsync(
                        response,
                        sequence,
                        cancellationToken);
                    continue;
                }

                readCancellation.Cancel();
                await IgnoreCanceledReadAsync(readTask);
                await response.WriteAsync(
                    ": keep-alive\n\n",
                    cancellationToken);
                await response.Body.FlushAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            // O navegador fechou a página ou o EventSource foi substituído.
        }
    }

    private static async Task WriteWorkspaceEventAsync(
        HttpResponse response,
        long sequence,
        CancellationToken cancellationToken)
    {
        var eventId = sequence.ToString(CultureInfo.InvariantCulture);
        await response.WriteAsync(
            $"id: {eventId}\nevent: workspace\ndata: refresh\n\n",
            cancellationToken);
        await response.Body.FlushAsync(cancellationToken);
    }

    private static async Task IgnoreCanceledReadAsync(Task<long> readTask)
    {
        try
        {
            await readTask;
        }
        catch (OperationCanceledException)
        {
        }
        catch (ChannelClosedException)
        {
        }
    }
}
