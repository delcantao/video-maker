using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;

namespace VideoMaker.Worker;

public sealed class ShortsAutomationWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<ShortsOptions> options,
    ILogger<ShortsAutomationWorker> logger) : BackgroundService
{
    private readonly ShortsOptions _options = options.Value;

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            logger.LogInformation(
                "Automação de Shorts desativada. Use Shorts:Enabled=true para iniciar o ciclo.");
            return;
        }

        var cycleInterval = TimeSpan.FromMinutes(
            Math.Max(1, _options.PollIntervalMinutes));
        var pipelineInterval = TimeSpan.FromSeconds(
            Math.Max(2, _options.PipelinePollIntervalSeconds));
        var nextCycleAt = DateTimeOffset.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var automation = scope.ServiceProvider
                    .GetRequiredService<IShortsAutomationService>();
                if (DateTimeOffset.UtcNow >= nextCycleAt)
                {
                    var result = await automation.RunCycleAsync(stoppingToken);
                    nextCycleAt = DateTimeOffset.UtcNow.Add(cycleInterval);
                    logger.LogInformation(
                        "Ciclo de Shorts concluído: {Imported} importados, " +
                        "{Processed} processados, {Queued} enfileirados e " +
                        "{Advanced} etapas avançadas.",
                        result.Imported,
                        result.QuestionsProcessed,
                        result.VideosQueued,
                        result.JobsAdvanced);
                }
                else
                {
                    var advanced = await automation.AdvanceJobsAsync(
                        stoppingToken);
                    if (advanced > 0)
                    {
                        logger.LogInformation(
                            "{Count} etapa(s) do pipeline de Shorts avançada(s).",
                            advanced);
                    }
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
                    "O ciclo automático de Shorts falhou.");
            }

            await Task.Delay(pipelineInterval, stoppingToken);
        }
    }
}
