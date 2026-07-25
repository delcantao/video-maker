using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace VideoMaker.Infrastructure;

internal static class FfmpegProcess
{
    public static async Task RunAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Não foi possível iniciar o FFmpeg.");
            var standardError = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            var error = await standardError;
            if (process.ExitCode != 0)
            {
                logger.LogError(
                    "FFmpeg terminou com código {ExitCode}: {Error}",
                    process.ExitCode,
                    error.Length <= 2_000 ? error : error[^2_000..]);
                throw new InvalidOperationException(
                    $"O FFmpeg não conseguiu processar a mídia (código {process.ExitCode}).");
            }
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            throw new InvalidOperationException(
                "FFmpeg não foi encontrado. Configure Ffmpeg:ExecutablePath ou execute o projeto com Docker.",
                exception);
        }
    }
}
