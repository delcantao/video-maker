using VideoMaker.Infrastructure;

namespace VideoMaker.Tests;

public sealed class BackgroundMusicPlaylistSelectorTests
{
    [Fact]
    public void SelectAlternatesTracksInPlaylistOrder()
    {
        var selector = new BackgroundMusicPlaylistSelector();
        string[] tracks = ["chill.mp3", "calm.mp3"];

        Assert.Equal("chill.mp3", selector.Select(tracks));
        Assert.Equal("calm.mp3", selector.Select(tracks));
        Assert.Equal("chill.mp3", selector.Select(tracks));
        Assert.Equal("calm.mp3", selector.Select(tracks));
    }

    [Fact]
    public void SelectRejectsAnEmptyPlaylist()
    {
        var selector = new BackgroundMusicPlaylistSelector();

        var exception = Assert.Throws<InvalidOperationException>(
            () => selector.Select([]));

        Assert.Contains("não possui faixas", exception.Message);
    }
}
