using System.Collections.Concurrent;
using System.Threading.Channels;

namespace VideoMaker.Infrastructure.Realtime;

public sealed class ProjectChangeHub
{
    private readonly ConcurrentDictionary<
        Guid,
        ConcurrentDictionary<Guid, Channel<long>>> _subscribers = new();
    private long _sequence;

    public long CurrentSequence => Interlocked.Read(ref _sequence);

    public ProjectChangeSubscription Subscribe(Guid projectId)
    {
        var subscriptionId = Guid.NewGuid();
        var channel = Channel.CreateBounded<long>(
            new BoundedChannelOptions(1)
            {
                AllowSynchronousContinuations = false,
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            });
        var projectSubscribers = _subscribers.GetOrAdd(
            projectId,
            static _ => new ConcurrentDictionary<Guid, Channel<long>>());
        projectSubscribers[subscriptionId] = channel;

        return new ProjectChangeSubscription(
            this,
            projectId,
            subscriptionId,
            channel.Reader);
    }

    public void Publish(Guid projectId)
    {
        if (!_subscribers.TryGetValue(projectId, out var subscribers))
        {
            return;
        }

        var sequence = Interlocked.Increment(ref _sequence);
        foreach (var channel in subscribers.Values)
        {
            channel.Writer.TryWrite(sequence);
        }
    }

    public void PublishAll()
    {
        foreach (var projectId in _subscribers.Keys)
        {
            Publish(projectId);
        }
    }

    internal void Unsubscribe(Guid projectId, Guid subscriptionId)
    {
        if (!_subscribers.TryGetValue(projectId, out var subscribers) ||
            !subscribers.TryRemove(subscriptionId, out var channel))
        {
            return;
        }

        channel.Writer.TryComplete();
        if (subscribers.IsEmpty)
        {
            _subscribers.TryRemove(
                new KeyValuePair<
                    Guid,
                    ConcurrentDictionary<Guid, Channel<long>>>(
                    projectId,
                    subscribers));
        }
    }
}

public sealed class ProjectChangeSubscription : IAsyncDisposable
{
    private readonly ProjectChangeHub _hub;
    private readonly Guid _projectId;
    private readonly Guid _subscriptionId;
    private int _disposed;

    internal ProjectChangeSubscription(
        ProjectChangeHub hub,
        Guid projectId,
        Guid subscriptionId,
        ChannelReader<long> reader)
    {
        _hub = hub;
        _projectId = projectId;
        _subscriptionId = subscriptionId;
        Reader = reader;
    }

    public ChannelReader<long> Reader { get; }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _hub.Unsubscribe(_projectId, _subscriptionId);
        }

        return ValueTask.CompletedTask;
    }
}
