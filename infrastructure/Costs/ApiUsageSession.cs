using VideoMaker.Domain;

namespace VideoMaker.Infrastructure.Costs;

public sealed class ApiUsageSession
{
    private readonly IVideoApiUsageTracker? _tracker;
    private bool _finished;
    private ApiUsageCompletion? _latestCompletion;

    private ApiUsageSession(IVideoApiUsageTracker? tracker, Guid id)
    {
        _tracker = tracker;
        Id = id;
    }

    public Guid Id { get; }

    public void Capture(ApiUsageCompletion completion) =>
        _latestCompletion = completion;

    public static async Task<ApiUsageSession> StartAsync(
        IVideoApiUsageTracker? tracker,
        ApiUsageStart start,
        CancellationToken cancellationToken)
    {
        if (tracker is null || start.VideoId == Guid.Empty)
        {
            return new ApiUsageSession(null, Guid.Empty);
        }

        var id = await tracker.StartAsync(start, cancellationToken);
        return new ApiUsageSession(tracker, id);
    }

    public async Task CompleteAsync(
        ApiUsageCompletion completion,
        CancellationToken cancellationToken)
    {
        if (_finished || _tracker is null)
        {
            return;
        }

        _latestCompletion = completion;
        await _tracker.CompleteAsync(Id, completion, cancellationToken);
        _finished = true;
    }

    public async Task FailAsync(
        Exception exception,
        ApiUsageCompletion? completion = null)
    {
        if (_finished || _tracker is null)
        {
            return;
        }

        var message = exception is ProviderException providerException
            ? providerException.UserMessage
            : "A chamada ao provedor falhou antes de retornar um resultado válido.";
        await _tracker.FailAsync(
            Id,
            exception.GetType().Name,
            message,
            completion ?? _latestCompletion,
            CancellationToken.None);
        _finished = true;
    }

    public async Task CancelAsync()
    {
        if (_finished || _tracker is null)
        {
            return;
        }

        await _tracker.CancelAsync(Id, CancellationToken.None);
        _finished = true;
    }
}
