namespace VideoMaker.Infrastructure;

public static class VideoDuration
{
    public const int ViduQ2MaximumSeconds = 10;

    public static int NormalizeForVeo(int requestedSeconds) =>
        requestedSeconds <= 4 ? 4 : requestedSeconds <= 6 ? 6 : 8;

    public static int NormalizeForViduQ2(int requestedSeconds) =>
        Math.Clamp(requestedSeconds, 1, ViduQ2MaximumSeconds);
}
