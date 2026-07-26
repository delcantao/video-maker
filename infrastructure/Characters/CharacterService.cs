using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Infrastructure;

public sealed class CharacterService(
    VideoMakerDbContext db,
    IOptions<AiProviderOptions> aiOptions) : ICharacterService
{
    private readonly SpeechProviderOptions _speech = aiOptions.Value.Speech;

    public async Task<Character> ResolveAsync(
        Guid? characterId,
        CancellationToken cancellationToken)
    {
        Character? character = null;
        if (characterId.HasValue)
        {
            character = await db.Characters
                .SingleOrDefaultAsync(
                    item => item.Id == characterId.Value && item.IsActive,
                    cancellationToken);
        }

        character ??= await db.Characters
            .SingleOrDefaultAsync(
                item => item.IsDefault && item.IsActive,
                cancellationToken);

        return character ?? throw new InvalidOperationException(
            "Nenhum personagem padrão ativo foi configurado.");
    }

    public async Task<ProjectCharacterSnapshot> EnsureProjectCharacterAsync(
        VideoProject project,
        CancellationToken cancellationToken)
    {
        if (project.CharacterId.HasValue &&
            !string.IsNullOrWhiteSpace(project.CharacterName) &&
            !string.IsNullOrWhiteSpace(project.CharacterSystemPrompt))
        {
            if (string.IsNullOrWhiteSpace(project.VoiceProvider) ||
                (string.IsNullOrWhiteSpace(project.VoiceId) &&
                 !string.IsNullOrWhiteSpace(_speech.VoiceId)))
            {
                var fallbackVoice = ResolveVoice(
                    project.VoiceProvider,
                    project.VoiceId);
                project.VoiceProvider = fallbackVoice.Provider;
                project.VoiceId = fallbackVoice.VoiceId;
            }

            return new ProjectCharacterSnapshot(
                project.CharacterId.Value,
                project.CharacterName,
                project.CharacterSystemPrompt,
                project.VoiceProvider ?? _speech.Provider,
                project.VoiceId);
        }

        var character = await ResolveAsync(project.CharacterId, cancellationToken);
        var voice = ResolveVoice(character.VoiceProvider, character.VoiceId);
        project.CharacterId = character.Id;
        project.CharacterName = character.Name;
        project.CharacterSystemPrompt = character.SystemPrompt;
        project.VoiceProvider = voice.Provider;
        project.VoiceId = voice.VoiceId;
        return new ProjectCharacterSnapshot(
            character.Id,
            character.Name,
            character.SystemPrompt,
            voice.Provider,
            voice.VoiceId);
    }

    public async Task<Character> SaveAsync(
        Guid? characterId,
        CharacterSettings settings,
        CancellationToken cancellationToken)
    {
        Validate(settings);
        var character = characterId.HasValue
            ? await db.Characters.SingleOrDefaultAsync(
                item => item.Id == characterId.Value,
                cancellationToken)
                ?? throw new InvalidOperationException(
                    "O personagem informado não existe.")
            : new Character();

        if (character.IsDefault && !settings.IsDefault)
        {
            throw new InvalidOperationException(
                "Defina outro personagem como padrão antes de remover este padrão.");
        }

        IDbContextTransaction? transaction = null;
        if (settings.IsDefault && db.Database.IsRelational())
        {
            transaction = await db.Database.BeginTransactionAsync(
                cancellationToken);
        }

        try
        {
            if (settings.IsDefault)
            {
                var previousDefaults = await db.Characters
                    .Where(item =>
                        item.IsDefault &&
                        item.Id != character.Id)
                    .ToListAsync(cancellationToken);
                if (previousDefaults.Count > 0)
                {
                    foreach (var previousDefault in previousDefaults)
                    {
                        previousDefault.IsDefault = false;
                        previousDefault.UpdatedAt = DateTimeOffset.UtcNow;
                    }

                    await db.SaveChangesAsync(cancellationToken);
                }
            }

            Apply(character, settings);
            if (!characterId.HasValue)
            {
                db.Characters.Add(character);
            }

            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return character;
        }
        catch
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }

            throw;
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }
    }

    public async Task DeleteAsync(
        Guid characterId,
        CancellationToken cancellationToken)
    {
        var character = await db.Characters
            .SingleOrDefaultAsync(
                item => item.Id == characterId,
                cancellationToken)
            ?? throw new InvalidOperationException(
                "O personagem informado não existe.");
        if (character.IsDefault)
        {
            throw new InvalidOperationException(
                "Defina outro personagem como padrão antes de excluir este personagem.");
        }

        db.Characters.Remove(character);
        await db.SaveChangesAsync(cancellationToken);
    }

    private (string Provider, string? VoiceId) ResolveVoice(
        string? provider,
        string? voiceId)
    {
        var matchesActiveProvider = !string.IsNullOrWhiteSpace(provider) &&
            provider.Equals(
                _speech.Provider,
                StringComparison.OrdinalIgnoreCase);
        var hasUsableVoice = matchesActiveProvider &&
            string.Equals(
                NullIfBlank(voiceId),
                NullIfBlank(_speech.VoiceId),
                StringComparison.Ordinal);
        return hasUsableVoice
            ? (provider!.Trim(), NullIfBlank(voiceId))
            : (_speech.Provider, NullIfBlank(_speech.VoiceId));
    }

    private static void Apply(Character character, CharacterSettings settings)
    {
        character.Name = settings.Name.Trim();
        character.Description = settings.Description.Trim();
        character.SystemPrompt = settings.SystemPrompt.Trim();
        character.Country = settings.Country.Trim();
        character.State = settings.State.Trim();
        character.City = settings.City.Trim();
        character.Neighborhood = settings.Neighborhood.Trim();
        character.LanguageVariant = settings.LanguageVariant.Trim();
        character.CulturalPerspective = settings.CulturalPerspective.Trim();
        character.Tone = settings.Tone.Trim();
        character.RegionalismIntensity =
            settings.RegionalismIntensity.Trim();
        character.VoiceProvider = settings.VoiceProvider.Trim();
        character.VoiceId = NullIfBlank(settings.VoiceId);
        character.IsDefault = settings.IsDefault;
        character.IsActive = settings.IsDefault || settings.IsActive;
        character.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private static void Validate(CharacterSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.Name))
        {
            throw new InvalidOperationException(
                "Informe o nome do personagem.");
        }

        if (string.IsNullOrWhiteSpace(settings.SystemPrompt))
        {
            throw new InvalidOperationException(
                "Informe o prompt de identidade do personagem.");
        }

        if (string.IsNullOrWhiteSpace(settings.VoiceProvider))
        {
            throw new InvalidOperationException(
                "Informe o provedor de voz do personagem.");
        }
    }

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
