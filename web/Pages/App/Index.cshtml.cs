using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.Data;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Web.Pages.App;

public sealed class IndexModel(
    VideoMakerDbContext db,
    IOptions<LongFormGenerationOptions> longFormOptions,
    IOptions<AiVideoGenerationOptions> aiVideoOptions) : PageModel
{
    public IReadOnlyList<ProjectListItem> RecentProjects { get; private set; } = [];
    public IReadOnlyList<Character> ActiveCharacters { get; private set; } = [];
    public Guid? SelectedCharacterId { get; private set; }
    public bool LongFormEnabled => longFormOptions.Value.Enabled;
    public string LongFormModel => longFormOptions.Value.TextModel;
    public string AiVideoLabel => aiVideoOptions.Value.Enabled
        ? aiVideoOptions.Value.Provider
        : "vídeo IA requer configuração";

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        ActiveCharacters = await db.Characters
            .AsNoTracking()
            .Where(character => character.IsActive)
            .OrderByDescending(character => character.IsDefault)
            .ThenBy(character => character.Name)
            .ToListAsync(cancellationToken);
        SelectedCharacterId = ActiveCharacters
            .FirstOrDefault(character => character.IsDefault)?.Id
            ?? ActiveCharacters.FirstOrDefault()?.Id;

        RecentProjects = await db.Projects
            .AsNoTracking()
            .OrderByDescending(x => x.CreatedAt)
            .Take(3)
            .Select(x => new ProjectListItem(
                x.Id,
                x.Title,
                x.OriginalQuestion,
                x.Kind,
                x.Status,
                x.ProgressPercent,
                x.CreatedAt,
                x.Scenes.Count))
            .ToListAsync(cancellationToken);
    }
}
