namespace VideoMaker.Infrastructure;

public static class VideoDuration
{
    public static int NormalizeForVeo(int requestedSeconds) =>
        requestedSeconds <= 4 ? 4 : requestedSeconds <= 6 ? 6 : 8;
}
