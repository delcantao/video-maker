namespace VideoMaker.Infrastructure;

public sealed class BackgroundMusicPlaylistSelector
{
    private long _selectionCount;

    public string Select(IReadOnlyList<string> tracks)
    {
        if (tracks.Count == 0)
        {
            throw new InvalidOperationException(
                "A playlist de música de fundo não possui faixas disponíveis.");
        }

        var selection = Interlocked.Increment(ref _selectionCount) - 1;
        var index = (int)(selection % tracks.Count);
        return tracks[index];
    }
}
