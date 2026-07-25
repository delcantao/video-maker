using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.Data;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Web.Pages;

public sealed class IndexModel(VideoMakerDbContext db) : PageModel
{
    public IReadOnlyList<ProjectListItem> RecentProjects { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        RecentProjects = await db.Projects
            .AsNoTracking()
            .OrderByDescending(x => x.CreatedAt)
            .Take(3)
            .Select(x => new ProjectListItem(
                x.Id,
                x.Title,
                x.OriginalQuestion,
                x.Status,
                x.ProgressPercent,
                x.CreatedAt,
                x.Scenes.Count))
            .ToListAsync(cancellationToken);
    }
}
