using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class FakeTextToSpeechService(
    LocalFileStorage storage,
    IOptions<AiProviderOptions> options) : ITextToSpeechService
{
    private readonly int _delayMilliseconds =
        Math.Max(0, options.Value.Fake.DelayMilliseconds);

    public async Task<SpeechGenerationResult> GenerateAsync(
        SpeechGenerationRequest request,
        CancellationToken cancellationToken)
    {
        await DelayAsync(cancellationToken);
        var words = request.Text.Split(
            [' ', '\r', '\n', '\t'],
            StringSplitOptions.RemoveEmptyEntries);
        var calculatedDuration = Math.Clamp(words.Length / 2.4, 4, 8);
        var duration = request.TargetDurationSeconds > 0
            ? request.TargetDurationSeconds
            : Math.Round(calculatedDuration, 3);
        var audioRelativePath = storage.GetSceneFile(
            request.ProjectId,
            request.SceneId,
            "narration.wav");
        var alignmentRelativePath = storage.GetSceneFile(
            request.ProjectId,
            request.SceneId,
            "alignment.json");
        WriteWaveFile(
            storage.PrepareFile(audioRelativePath),
            request.Text,
            duration,
            cancellationToken);

        var alignment = CreateAlignment(words, duration);
        await File.WriteAllTextAsync(
            storage.PrepareFile(alignmentRelativePath),
            JsonSerializer.Serialize(
                alignment,
                new JsonSerializerOptions { WriteIndented = true }),
            cancellationToken);

        return new SpeechGenerationResult
        {
            AudioFilePath = audioRelativePath,
            AlignmentFilePath = alignmentRelativePath,
            DurationSeconds = duration,
            Alignment = alignment,
            Provider = "Fake",
            Model = "fake-speech"
        };
    }

    private async Task DelayAsync(CancellationToken cancellationToken)
    {
        if (_delayMilliseconds > 0)
        {
            await Task.Delay(_delayMilliseconds, cancellationToken);
        }
    }

    private static IReadOnlyList<SpeechAlignmentItem> CreateAlignment(
        IReadOnlyList<string> words,
        double duration)
    {
        if (words.Count == 0)
        {
            return [];
        }

        var wordDuration = duration / words.Count;
        return words.Select((word, index) => new SpeechAlignmentItem
        {
            Text = word,
            StartSeconds = Math.Round(index * wordDuration, 3),
            EndSeconds = Math.Round((index + 1) * wordDuration, 3)
        }).ToArray();
    }

    private static void WriteWaveFile(
        string path,
        string narration,
        double durationSeconds,
        CancellationToken cancellationToken)
    {
        const int sampleRate = 16_000;
        const short bitsPerSample = 16;
        const short channels = 1;
        var sampleCount = (int)(sampleRate * durationSeconds);
        var dataLength = sampleCount * channels * (bitsPerSample / 8);

        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: false);
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataLength);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * (bitsPerSample / 8));
        writer.Write((short)(channels * (bitsPerSample / 8)));
        writer.Write(bitsPerSample);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataLength);

        var tone = 180 + Math.Abs(narration.GetHashCode(StringComparison.Ordinal)) % 100;
        for (var i = 0; i < sampleCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var envelope = Math.Min(1, Math.Min(i / 1_200d, (sampleCount - i) / 1_200d));
            var value = Math.Sin(2 * Math.PI * tone * i / sampleRate) * 0.035 * envelope;
            writer.Write((short)(value * short.MaxValue));
        }
    }
}
