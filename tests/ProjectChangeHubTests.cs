using VideoMaker.Infrastructure.Realtime;

namespace VideoMaker.Tests;

public sealed class ProjectChangeHubTests
{
    [Fact]
    public async Task PublishNotifiesOnlySubscribersForChangedProject()
    {
        var hub = new ProjectChangeHub();
        var changedProjectId = Guid.NewGuid();
        var otherProjectId = Guid.NewGuid();
        await using var changedProject =
            hub.Subscribe(changedProjectId);
        await using var otherProject =
            hub.Subscribe(otherProjectId);

        hub.Publish(changedProjectId);

        Assert.True(changedProject.Reader.TryRead(out var sequence));
        Assert.True(sequence > 0);
        Assert.False(otherProject.Reader.TryRead(out _));
    }

    [Fact]
    public async Task PendingNotificationsAreCoalescedToLatestSequence()
    {
        var hub = new ProjectChangeHub();
        var projectId = Guid.NewGuid();
        await using var subscription = hub.Subscribe(projectId);

        hub.Publish(projectId);
        hub.Publish(projectId);

        Assert.True(subscription.Reader.TryRead(out var sequence));
        Assert.Equal(hub.CurrentSequence, sequence);
        Assert.False(subscription.Reader.TryRead(out _));
    }

    [Fact]
    public async Task PublishAllSynchronizesEveryActiveProject()
    {
        var hub = new ProjectChangeHub();
        await using var first = hub.Subscribe(Guid.NewGuid());
        await using var second = hub.Subscribe(Guid.NewGuid());

        hub.PublishAll();

        Assert.True(first.Reader.TryRead(out _));
        Assert.True(second.Reader.TryRead(out _));
    }
}
