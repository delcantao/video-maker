namespace VideoMaker.Domain;

public sealed class Character
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string SystemPrompt { get; set; } = "";
    public string Country { get; set; } = "";
    public string State { get; set; } = "";
    public string City { get; set; } = "";
    public string Neighborhood { get; set; } = "";
    public string LanguageVariant { get; set; } = "pt-BR";
    public string CulturalPerspective { get; set; } = "";
    public string Tone { get; set; } = "";
    public string RegionalismIntensity { get; set; } = "";
    public string VoiceProvider { get; set; } = "";
    public string? VoiceId { get; set; }
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<VideoProject> Projects { get; set; } = [];
}

public sealed class CharacterSettings
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string SystemPrompt { get; set; } = "";
    public string Country { get; set; } = "";
    public string State { get; set; } = "";
    public string City { get; set; } = "";
    public string Neighborhood { get; set; } = "";
    public string LanguageVariant { get; set; } = "pt-BR";
    public string CulturalPerspective { get; set; } = "";
    public string Tone { get; set; } = "";
    public string RegionalismIntensity { get; set; } = "";
    public string VoiceProvider { get; set; } = "";
    public string? VoiceId { get; set; }
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed record ProjectCharacterSnapshot(
    Guid CharacterId,
    string Name,
    string SystemPrompt,
    string VoiceProvider,
    string? VoiceId);

public interface ICharacterService
{
    Task<Character> ResolveAsync(
        Guid? characterId,
        CancellationToken cancellationToken);

    Task<ProjectCharacterSnapshot> EnsureProjectCharacterAsync(
        VideoProject project,
        CancellationToken cancellationToken);

    Task<Character> SaveAsync(
        Guid? characterId,
        CharacterSettings settings,
        CancellationToken cancellationToken);

    Task DeleteAsync(Guid characterId, CancellationToken cancellationToken);
}

public static class DefaultCharacters
{
    public static readonly Guid InaeId =
        Guid.Parse("50000000-0000-0000-0000-000000000001");
}
