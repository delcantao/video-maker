using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Tests;

public sealed class CharacterServiceTests
{
    [Fact]
    public async Task UsesDefaultWhenSelectionIsMissingOrInactive()
    {
        await using var db = CreateDb();
        var defaultCharacter = CreateCharacter(
            "Inaê",
            isDefault: true);
        var inactive = CreateCharacter("Inativa");
        inactive.IsActive = false;
        db.Characters.AddRange(defaultCharacter, inactive);
        await db.SaveChangesAsync();
        var service = CreateService(db);

        var missingProject = new VideoProject();
        var inactiveProject = new VideoProject
        {
            CharacterId = inactive.Id
        };
        var missingSnapshot = await service.EnsureProjectCharacterAsync(
            missingProject,
            CancellationToken.None);
        var inactiveSnapshot = await service.EnsureProjectCharacterAsync(
            inactiveProject,
            CancellationToken.None);

        Assert.Equal(defaultCharacter.Id, missingSnapshot.CharacterId);
        Assert.Equal(defaultCharacter.Id, inactiveSnapshot.CharacterId);
        Assert.Equal("Inaê", missingProject.CharacterName);
        Assert.Equal("ElevenLabs", missingProject.VoiceProvider);
        Assert.Equal("configured-voice", missingProject.VoiceId);
    }

    [Fact]
    public async Task KeepsExistingProjectSnapshotAfterCharacterChanges()
    {
        await using var db = CreateDb();
        var character = CreateCharacter(
            "Inaê",
            isDefault: true);
        db.Characters.Add(character);
        await db.SaveChangesAsync();
        var service = CreateService(db);
        var project = new VideoProject
        {
            CharacterId = character.Id
        };

        await service.EnsureProjectCharacterAsync(
            project,
            CancellationToken.None);
        character.Name = "Nome alterado";
        character.SystemPrompt = "Prompt alterado";
        await db.SaveChangesAsync();
        var snapshot = await service.EnsureProjectCharacterAsync(
            project,
            CancellationToken.None);

        Assert.Equal("Inaê", snapshot.Name);
        Assert.Equal("Identidade da Inaê.", snapshot.SystemPrompt);
    }

    [Fact]
    public async Task SettingAnotherDefaultLeavesExactlyOneDefault()
    {
        await using var db = CreateDb();
        var current = CreateCharacter(
            "Inaê",
            isDefault: true);
        var replacement = CreateCharacter("Lia");
        db.Characters.AddRange(current, replacement);
        await db.SaveChangesAsync();
        var service = CreateService(db);

        await service.SaveAsync(
            replacement.Id,
            SettingsFor(replacement, isDefault: true),
            CancellationToken.None);

        Assert.Single(
            await db.Characters
                .Where(character => character.IsDefault)
                .ToListAsync());
        Assert.False(current.IsDefault);
        Assert.True(replacement.IsDefault);
        Assert.True(replacement.IsActive);
    }

    [Fact]
    public async Task DoesNotDeleteOrUnsetCurrentDefault()
    {
        await using var db = CreateDb();
        var character = CreateCharacter(
            "Inaê",
            isDefault: true);
        db.Characters.Add(character);
        await db.SaveChangesAsync();
        var service = CreateService(db);

        var deleteError = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.DeleteAsync(
                character.Id,
                CancellationToken.None));
        var unsetError = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.SaveAsync(
                character.Id,
                SettingsFor(character, isDefault: false),
                CancellationToken.None));

        Assert.Contains("padrão", deleteError.Message);
        Assert.Contains("padrão", unsetError.Message);
    }

    private static VideoMakerDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<VideoMakerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options);

    private static CharacterService CreateService(VideoMakerDbContext db) =>
        new(
            db,
            Options.Create(new AiProviderOptions
            {
                Speech = new SpeechProviderOptions
                {
                    Provider = "ElevenLabs",
                    VoiceId = "configured-voice"
                }
            }));

    private static Character CreateCharacter(
        string name,
        bool isDefault = false) => new()
    {
        Name = name,
        Description = $"Descrição de {name}.",
        SystemPrompt = $"Identidade da {name}.",
        Country = "Brasil",
        LanguageVariant = "pt-BR",
        VoiceProvider = "ElevenLabs",
        VoiceId = "configured-voice",
        IsDefault = isDefault,
        IsActive = true
    };

    private static CharacterSettings SettingsFor(
        Character character,
        bool isDefault) => new()
    {
        Name = character.Name,
        Description = character.Description,
        SystemPrompt = character.SystemPrompt,
        Country = character.Country,
        State = character.State,
        City = character.City,
        Neighborhood = character.Neighborhood,
        LanguageVariant = character.LanguageVariant,
        CulturalPerspective = character.CulturalPerspective,
        Tone = character.Tone,
        RegionalismIntensity = character.RegionalismIntensity,
        VoiceProvider = character.VoiceProvider,
        VoiceId = character.VoiceId,
        IsDefault = isDefault,
        IsActive = true
    };
}
