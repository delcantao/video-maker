using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Web.Pages.Characters;

public sealed class EditModel(
    VideoMakerDbContext db,
    ICharacterService characters,
    IOptions<AiProviderOptions> aiOptions) : PageModel
{
    private readonly SpeechProviderOptions _speech = aiOptions.Value.Speech;

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public Guid? CharacterId { get; private set; }
    public bool IsExisting { get; private set; }
    public bool IsCurrentDefault { get; private set; }
    public string ConfiguredVoiceProvider => _speech.Provider;
    public string ConfiguredVoiceId => _speech.VoiceId;

    public async Task<IActionResult> OnGetAsync(
        Guid? id,
        CancellationToken cancellationToken)
    {
        CharacterId = id;
        if (!id.HasValue)
        {
            Input.VoiceProvider = _speech.Provider;
            Input.VoiceId = _speech.VoiceId;
            return Page();
        }

        var character = await db.Characters
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == id.Value,
                cancellationToken);
        if (character is null)
        {
            return NotFound();
        }

        IsExisting = true;
        IsCurrentDefault = character.IsDefault;
        Input = InputModel.From(character);
        Input.VoiceProvider = _speech.Provider;
        Input.VoiceId = _speech.VoiceId;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(
        Guid? id,
        CancellationToken cancellationToken)
    {
        CharacterId = id;
        IsExisting = id.HasValue;
        IsCurrentDefault = id.HasValue &&
            await db.Characters.AnyAsync(
                item => item.Id == id.Value && item.IsDefault,
                cancellationToken);
        if (!ModelState.IsValid)
        {
            return Page();
        }

        try
        {
            var character = await characters.SaveAsync(
                id,
                Input.ToSettings(),
                cancellationToken);
            TempData["CharacterMessage"] =
                $"Personagem “{character.Name}” salvo.";
            return RedirectToPage("/Characters/Index");
        }
        catch (InvalidOperationException exception)
        {
            ModelState.AddModelError(string.Empty, exception.Message);
            return Page();
        }
    }

    public async Task<IActionResult> OnPostDeleteAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        try
        {
            await characters.DeleteAsync(id, cancellationToken);
            TempData["CharacterMessage"] = "Personagem excluído.";
            return RedirectToPage("/Characters/Index");
        }
        catch (InvalidOperationException exception)
        {
            CharacterId = id;
            IsExisting = true;
            IsCurrentDefault = await db.Characters.AnyAsync(
                item => item.Id == id && item.IsDefault,
                cancellationToken);
            ModelState.AddModelError(string.Empty, exception.Message);
            return Page();
        }
    }

    public sealed class InputModel
    {
        [Required(ErrorMessage = "Informe o nome.")]
        [StringLength(120)]
        public string Name { get; set; } = "";

        [StringLength(2_000)]
        public string Description { get; set; } = "";

        [Required(ErrorMessage = "Informe o prompt de identidade.")]
        public string SystemPrompt { get; set; } = "";

        [StringLength(100)]
        public string Country { get; set; } = "";

        [StringLength(100)]
        public string State { get; set; } = "";

        [StringLength(100)]
        public string City { get; set; } = "";

        [StringLength(120)]
        public string Neighborhood { get; set; } = "";

        [StringLength(20)]
        public string LanguageVariant { get; set; } = "pt-BR";

        [StringLength(2_000)]
        public string CulturalPerspective { get; set; } = "";

        [StringLength(500)]
        public string Tone { get; set; } = "";

        [StringLength(80)]
        public string RegionalismIntensity { get; set; } = "Baixa";

        public string VoiceProvider { get; set; } = "";
        public string? VoiceId { get; set; }
        public bool IsDefault { get; set; }
        public bool IsActive { get; set; } = true;

        public CharacterSettings ToSettings() => new()
        {
            Name = Name,
            Description = Description,
            SystemPrompt = SystemPrompt,
            Country = Country,
            State = State,
            City = City,
            Neighborhood = Neighborhood,
            LanguageVariant = LanguageVariant,
            CulturalPerspective = CulturalPerspective,
            Tone = Tone,
            RegionalismIntensity = RegionalismIntensity,
            VoiceProvider = VoiceProvider,
            VoiceId = VoiceId,
            IsDefault = IsDefault,
            IsActive = IsActive
        };

        public static InputModel From(Character character) => new()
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
            IsDefault = character.IsDefault,
            IsActive = character.IsActive
        };
    }
}
