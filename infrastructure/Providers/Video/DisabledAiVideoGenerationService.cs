using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class DisabledAiVideoGenerationService : IVideoGenerationService
{
    public Task<VideoGenerationResult> GenerateAsync(
        VideoGenerationRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        throw new ProviderException(
            "A geração de vídeo por IA está desativada. Configure " +
            "AiVideoGeneration:ApiKey e habilite AiVideoGeneration:Enabled " +
            "antes de gerar esta cena.");
    }
}
