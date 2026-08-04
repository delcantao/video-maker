using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Worker;

public sealed class ShortsAutomationWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<ShortsOptions> options,
    IOptions<EditorialQueueOptions> editorialOptions,
    ILogger<ShortsAutomationWorker> logger) : BackgroundService
{
    private readonly ShortsOptions _options = options.Value;
    private readonly EditorialQueueOptions _editorialOptions =
        editorialOptions.Value;

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        if (!_options.Enabled && !_editorialOptions.Enabled)
        {
            logger.LogInformation(
                "Automações de Shorts e fila editorial desativadas.");
            return;
        }

        await WaitForDatabaseAsync(stoppingToken);
        var shortsCycleInterval = TimeSpan.FromMinutes(
            Math.Max(1, _options.PollIntervalMinutes));
        var editorialCycleInterval = TimeSpan.FromMinutes(
            Math.Max(1, _editorialOptions.PollIntervalMinutes));
        var pipelineInterval = TimeSpan.FromSeconds(
            Math.Max(
                2,
                Math.Min(
                    _options.PipelinePollIntervalSeconds,
                    _editorialOptions.PipelinePollIntervalSeconds)));
        var nextShortsCycleAt = DateTimeOffset.MinValue;
        var nextEditorialCycleAt = DateTimeOffset.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var automation = scope.ServiceProvider
                    .GetRequiredService<IShortsAutomationService>();
                var advanced = 0;
                if (_options.Enabled &&
                    DateTimeOffset.UtcNow >= nextShortsCycleAt)
                {
                    var result = await automation.RunCycleAsync(stoppingToken);
                    nextShortsCycleAt =
                        DateTimeOffset.UtcNow.Add(shortsCycleInterval);
                    advanced += result.JobsAdvanced;
                    logger.LogInformation(
                        "Ciclo de Shorts concluído: {Imported} importados, " +
                        "{Processed} processados, {Queued} enfileirados e " +
                        "{Advanced} etapas avançadas.",
                        result.Imported,
                        result.QuestionsProcessed,
                        result.VideosQueued,
                        result.JobsAdvanced);
                }

                if (_editorialOptions.Enabled &&
                    DateTimeOffset.UtcNow >= nextEditorialCycleAt)
                {
                    var ideas = scope.ServiceProvider
                        .GetRequiredService<IManualContentIdeaService>();
                    var analyzed =
                        await ideas.AnalyzePendingEditorialQuestionsAsync(
                            _editorialOptions.MaxQuestionsPerBatch,
                            stoppingToken);
                    var queued =
                        await automation.QueueEditorialQuestionsAsync(
                            stoppingToken);
                    nextEditorialCycleAt =
                        DateTimeOffset.UtcNow.Add(editorialCycleInterval);
                    logger.LogInformation(
                        "Ciclo editorial concluído: {Analyzed} analisada(s) e " +
                        "{Queued} reservada(s).",
                        analyzed,
                        queued);
                }

                if (advanced == 0)
                {
                    advanced = await automation.AdvanceJobsAsync(
                        stoppingToken);
                }

                if (advanced > 0)
                {
                    logger.LogInformation(
                        "{Count} etapa(s) dos pipelines automáticos avançada(s).",
                        advanced);
                }
            }
            catch (OperationCanceledException) when (
                stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(
                    exception,
                    "O ciclo automático de conteúdo falhou.");
            }

            await Task.Delay(pipelineInterval, stoppingToken);
        }
    }

    private async Task WaitForDatabaseAsync(
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider
                    .GetRequiredService<VideoMakerDbContext>();
                await db.Database.MigrateAsync(cancellationToken);
                return;
            }
            catch (Exception exception) when (
                !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(
                    exception,
                    "Banco ainda indisponível para automação; nova tentativa em 2 segundos.");
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }
    }
}
