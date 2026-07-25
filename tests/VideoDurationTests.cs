using VideoMaker.Infrastructure;

namespace VideoMaker.Tests;

public sealed class VideoDurationTests
{
    [Theory]
    [InlineData(3, 4)]
    [InlineData(4, 4)]
    [InlineData(5, 6)]
    [InlineData(6, 6)]
    [InlineData(7, 8)]
    [InlineData(8, 8)]
    public void NormalizesVeoDuration(int requested, int expected)
    {
        Assert.Equal(expected, VideoDuration.NormalizeForVeo(requested));
    }
}
