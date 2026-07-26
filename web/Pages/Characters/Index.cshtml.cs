using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using VideoMaker.Domain;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Web.Pages.Characters;

public sealed class IndexModel(VideoMakerDbContext db) : PageModel
{
    public IReadOnlyList<Character> Characters { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Characters = await db.Characters
            .AsNoTracking()
            .OrderByDescending(character => character.IsDefault)
            .ThenBy(character => character.Name)
            .ToListAsync(cancellationToken);
    }
}
