using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.Data;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Worker;

public sealed class ProjectJobWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<WorkerOptions> options,
    ILogger<ProjectJobWorker> logger) : BackgroundService
{
    private readonly TimeSpan _pollInterval =
        TimeSpan.FromMilliseconds(Math.Max(250, options.Value.PollIntervalMilliseconds));
    private readonly int _maxAttempts = Math.Max(1, options.Value.MaxAttempts);
    private readonly TimeSpan _recoveryInterval = TimeSpan.FromSeconds(
        Math.Max(10, options.Value.AbandonedJobRecoveryIntervalSeconds));
    private DateTimeOffset _nextRecoveryAt = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await WaitForDatabaseAsync(stoppingToken);
        logger.LogInformation("Worker pronto para processar jobs.");

        while (!stoppingToken.IsCancellationRequested)
        {
            await RecoverAbandonedJobsIfDueAsync(stoppingToken);
            var processed = await TryProcessNextJobAsync(stoppingToken);
            if (!processed)
            {
                await Task.Delay(_pollInterval, stoppingToken);
            }
        }
    }

    private async Task RecoverAbandonedJobsIfDueAsync(
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        if (now < _nextRecoveryAt)
        {
            return;
        }

        _nextRecoveryAt = now.Add(_recoveryInterval);
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var recovery = scope.ServiceProvider
                .GetRequiredService<AbandonedJobRecoveryService>();
            await recovery.RecoverAsync(cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(
                exception,
                "Não foi possível verificar jobs abandonados.");
        }
    }

    private async Task<bool> TryProcessNextJobAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VideoMakerDbContext>();
        var candidateId = await db.Jobs
            .AsNoTracking()
            .Where(x =>
                x.Status == JobStatus.Pending &&
                (x.AvailableAt == null || x.AvailableAt <= DateTimeOffset.UtcNow))
            .OrderBy(x => x.CreatedAt)
            .Select(x => (Guid?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (candidateId is null)
        {
            return false;
        }

        var claimed = await db.Jobs
            .Where(x => x.Id == candidateId && x.Status == JobStatus.Pending)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(x => x.Status, JobStatus.Running)
                    .SetProperty(x => x.StartedAt, DateTimeOffset.UtcNow)
                    .SetProperty(x => x.AvailableAt, (DateTimeOffset?)null)
                    .SetProperty(x => x.Attempts, x => x.Attempts + 1),
                cancellationToken);
        if (claimed == 0)
        {
            return true;
        }

        var job = await db.Jobs.SingleAsync(x => x.Id == candidateId, cancellationToken);
        logger.LogInformation(
            "Executando {JobType} para o projeto {ProjectId}.",
            job.Type,
            job.ProjectId);

        try
        {
            var pipeline = scope.ServiceProvider.GetRequiredService<IProjectPipeline>();
            await pipeline.ExecuteAsync(job, cancellationToken);
            job.Status = JobStatus.Completed;
            job.CompletedAt = DateTimeOffset.UtcNow;
            job.Error = null;
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Job {JobId} concluído.", job.Id);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            job.Status = JobStatus.Pending;
            job.StartedAt = null;
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Job {JobId} falhou.", job.Id);
            if (exception is DbUpdateConcurrencyException concurrencyException)
            {
                foreach (var entry in concurrencyException.Entries)
                {
                    logger.LogError(
                        "Conflito de persistência em {Entity} no estado {State}: {Values}",
                        entry.Metadata.ClrType.Name,
                        entry.State,
                        entry.CurrentValues.ToObject());
                }
            }

            if (exception is ProviderException { IsTransient: true } providerException &&
                job.Attempts < _maxAttempts)
            {
                db.ChangeTracker.Clear();
                var retryJob = await db.Jobs.SingleAsync(
                    x => x.Id == candidateId,
                    CancellationToken.None);
                retryJob.Status = JobStatus.Pending;
                retryJob.StartedAt = null;
                retryJob.AvailableAt = DateTimeOffset.UtcNow.AddSeconds(
                    Math.Pow(2, retryJob.Attempts));
                retryJob.Error = providerException.UserMessage;

                var retryProject = await db.Projects.SingleAsync(
                    x => x.Id == retryJob.ProjectId,
                    CancellationToken.None);
                retryProject.Status = retryJob.Type switch
                {
                    JobType.UploadYouTube => ProjectStatus.Publishing,
                    JobType.Render => ProjectStatus.Rendering,
                    _ => ProjectStatus.Generating
                };
                retryProject.LastError =
                    $"Falha temporária; nova tentativa {retryJob.Attempts + 1} de {_maxAttempts}.";
                retryProject.UpdatedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(CancellationToken.None);
                logger.LogWarning(
                    "Job {JobId} reagendado após falha temporária.",
                    retryJob.Id);
                return true;
            }

            db.ChangeTracker.Clear();
            var failedJob = await db.Jobs.SingleAsync(
                x => x.Id == candidateId,
                CancellationToken.None);
            failedJob.Status = JobStatus.Failed;
            failedJob.CompletedAt = DateTimeOffset.UtcNow;
            failedJob.Error = ToUserMessage(exception);

            var project = await db.Projects.SingleAsync(
                x => x.Id == failedJob.ProjectId,
                CancellationToken.None);
            project.Status = ProjectStatus.Error;
            project.LastError = failedJob.Error;
            project.UpdatedAt = DateTimeOffset.UtcNow;

            if (failedJob.SceneId is not null)
            {
                var scene = await db.Scenes.SingleOrDefaultAsync(
                    x => x.Id == failedJob.SceneId,
                    CancellationToken.None);
                if (scene is not null)
                {
                    scene.Status = SceneStatus.Failed;
                }
            }

            await db.SaveChangesAsync(CancellationToken.None);
        }

        return true;
    }

    private async Task WaitForDatabaseAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<VideoMakerDbContext>();
                await db.Database.MigrateAsync(cancellationToken);
                return;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Banco ainda indisponível; nova tentativa em 2 segundos.");
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }
    }

    private static string ToUserMessage(Exception exception)
    {
        if (exception is ProviderException providerException)
        {
            return providerException.UserMessage;
        }

        var current = exception;
        while (current.InnerException is not null)
        {
            current = current.InnerException;
        }

        return current.Message.Length <= 1_000
            ? current.Message
            : current.Message[..1_000];
    }
}
