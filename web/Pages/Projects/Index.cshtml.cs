using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.Data;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Web.Pages.Projects;

public sealed class IndexModel(VideoMakerDbContext db) : PageModel
{
    public IReadOnlyList<ProjectListItem> Projects { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Projects = await db.Projects
            .AsNoTracking()
            .OrderByDescending(x => x.UpdatedAt)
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
