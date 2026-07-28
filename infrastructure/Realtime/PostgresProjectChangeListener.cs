using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace VideoMaker.Infrastructure.Realtime;

public sealed class PostgresProjectChangeListener(
    IConfiguration configuration,
    ProjectChangeHub hub,
    ILogger<PostgresProjectChangeListener> logger) : BackgroundService
{
    public const string ChannelName = "videomaker_project_changed";
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(2);
    private readonly string _connectionString =
        configuration.GetConnectionString("Default")
        ?? throw new InvalidOperationException(
            "ConnectionStrings:Default não foi configurada.");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ListenAsync(stoppingToken);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
                when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(
                    exception,
                    "O listener de atualizações dos projetos foi desconectado; reconectando em {DelaySeconds}s.",
                    ReconnectDelay.TotalSeconds);
                await Task.Delay(ReconnectDelay, stoppingToken);
            }
        }
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        connection.Notification += OnNotification;
        await connection.OpenAsync(cancellationToken);

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = $"LISTEN {ChannelName};";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        logger.LogInformation(
            "Escutando atualizações de projetos no canal PostgreSQL {ChannelName}.",
            ChannelName);

        // Se a conexão caiu enquanto o worker salvava alguma mudança, todos os
        // clientes ativos fazem uma sincronização ao reconectar.
        hub.PublishAll();

        while (!cancellationToken.IsCancellationRequested)
        {
            await connection.WaitAsync(cancellationToken);
        }
    }

    private void OnNotification(object sender, NpgsqlNotificationEventArgs args)
    {
        if (Guid.TryParse(args.Payload, out var projectId))
        {
            hub.Publish(projectId);
            return;
        }

        logger.LogWarning(
            "Payload inválido recebido no canal {ChannelName}: {Payload}.",
            ChannelName,
            args.Payload);
    }
}
