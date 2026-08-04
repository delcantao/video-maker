using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Web.Pages.ContentIdeas;

public sealed class IndexModel(
    VideoMakerDbContext db,
    IManualContentIdeaService ideas,
    IOptions<ManualContentIdeasOptions> options) : PageModel
{
    public ManualContentIdeasOptions Options { get; } = options.Value;

    [BindProperty]
    public CreateIdeaInput Input { get; set; } = new();

    [BindProperty]
    public EditIdeaInput Edit { get; set; } = new();

    public IReadOnlyList<Character> Characters { get; private set; } = [];
    public IReadOnlyList<ContentIdeaListItem> RecentIdeas { get; private set; } =
        [];
    public ContentIdeaDetails? SelectedIdea { get; private set; }
    public IReadOnlyList<ManualContentDuplicate> Duplicates { get; private set; } =
        [];
    public string? OperationMessage { get; private set; }
    public bool OperationFailed { get; private set; }

    public async Task OnGetAsync(
        Guid? id,
        CancellationToken cancellationToken)
    {
        Input = NewInput();
        await LoadAsync(id, cancellationToken);
    }

    public async Task<IActionResult> OnGetWorkspaceAsync(
        Guid? id,
        CancellationToken cancellationToken)
    {
        Input = NewInput();
        await LoadAsync(id, cancellationToken);
        return Partial("_Workspace", this);
    }

    public async Task<IActionResult> OnPostCreateAsync(
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(Input.Idea))
        {
            OperationFailed = true;
            OperationMessage = "Informe uma ideia para continuar.";
            await LoadAsync(null, cancellationToken);
            return Partial("_Workspace", this);
        }

        Guid? selectedId = null;
        try
        {
            var result = await ideas.CreateAsync(
                new CreateManualContentIdeaRequest(
                    Input.Idea,
                    Input.CharacterId,
                    Input.Priority,
                    Input.GenerateNow,
                    Input.IdempotencyKey,
                    User.Identity?.Name ?? "administrador local",
                    Input.Kind),
                cancellationToken);
            selectedId = result.QuestionId;
            OperationMessage = result.Message;
            OperationFailed = result.Status == QuestionStatus.Failed;
            Input = NewInput();
            ModelState.Clear();
        }
        catch (Exception exception)
        {
            OperationFailed = true;
            OperationMessage = UserMessage(exception);
        }

        await LoadAsync(selectedId, cancellationToken);
        return Partial("_Workspace", this);
    }

    public Task<IActionResult> OnPostApproveAsync(
        Guid id,
        bool force,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            id,
            token => ideas.ApproveAsync(id, force, token),
            cancellationToken);

    public Task<IActionResult> OnPostReplaceAsync(
        Guid id,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            id,
            token => ideas.ReplaceExistingAsync(id, token),
            cancellationToken);

    public Task<IActionResult> OnPostRejectAsync(
        Guid id,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            id,
            token => ideas.RejectAsync(id, token),
            cancellationToken);

    public Task<IActionResult> OnPostQueueAsync(
        Guid id,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            id,
            token => ideas.QueueAsync(
                id,
                startImmediately: false,
                token),
            cancellationToken);

    public Task<IActionResult> OnPostGenerateAsync(
        Guid id,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            id,
            token => ideas.QueueAsync(
                id,
                startImmediately: true,
                token),
            cancellationToken);

    public Task<IActionResult> OnPostAlternativeAsync(
        Guid id,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            id,
            token => ideas.GenerateAlternativeApproachAsync(id, token),
            cancellationToken);

    public Task<IActionResult> OnPostUpdateAsync(
        Guid id,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            id,
            token => ideas.UpdateAsync(
                id,
                Edit.Idea,
                Edit.CharacterId,
                Edit.Priority,
                Edit.Kind,
                token),
            cancellationToken);

    public Task<IActionResult> OnPostRetryAsync(
        Guid id,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            id,
            token => ideas.RetryAnalysisAsync(id, token),
            cancellationToken);

    private async Task<IActionResult> ExecuteAsync(
        Guid id,
        Func<CancellationToken, Task<ManualContentIdeaResult>> operation,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await operation(cancellationToken);
            OperationMessage = result.Message;
            OperationFailed = result.Status == QuestionStatus.Failed;
        }
        catch (Exception exception)
        {
            OperationFailed = true;
            OperationMessage = UserMessage(exception);
        }

        Input = NewInput();
        ModelState.Clear();
        await LoadAsync(id, cancellationToken);
        return Partial("_Workspace", this);
    }

    private async Task LoadAsync(
        Guid? selectedId,
        CancellationToken cancellationToken)
    {
        Characters = await db.Characters
            .AsNoTracking()
            .Where(item => item.IsActive)
            .OrderByDescending(item => item.IsDefault)
            .ThenBy(item => item.Name)
            .ToListAsync(cancellationToken);
        var entities = await db.Questions
            .AsNoTracking()
            .Include(item => item.Character)
            .Include(item => item.Cluster)
                .ThenInclude(item => item!.GeneratedVideos)
                    .ThenInclude(item => item.Publications)
            .Where(item => item.Source == ContentSource.Manual)
            .OrderByDescending(item => item.CreatedAt)
            .Take(30)
            .ToListAsync(cancellationToken);
        RecentIdeas = entities.Select(ToListItem).ToArray();

        var selected = selectedId.HasValue
            ? entities.FirstOrDefault(item => item.Id == selectedId) ??
              await db.Questions
                  .AsNoTracking()
                  .Include(item => item.Character)
                  .Include(item => item.Cluster)
                      .ThenInclude(item => item!.GeneratedVideos)
                          .ThenInclude(item => item.Publications)
                  .SingleOrDefaultAsync(
                      item =>
                          item.Id == selectedId &&
                          item.Source == ContentSource.Manual,
                      cancellationToken)
            : entities.FirstOrDefault();
        if (selected is null)
        {
            return;
        }

        SelectedIdea = ToDetails(selected);
        Edit = new EditIdeaInput
        {
            Idea = selected.RawInput,
            CharacterId = selected.CharacterId,
            Priority = selected.Priority,
            Kind = selected.TargetKind
        };
        Duplicates = await ideas.GetDuplicatesAsync(
            selected.Id,
            cancellationToken);
    }

    private CreateIdeaInput NewInput() => new()
    {
        IdempotencyKey = Guid.NewGuid(),
        Priority = Options.DefaultPriority,
        Kind = ProjectKind.YouTubeShort,
        CharacterId = Characters
            .FirstOrDefault(item => item.IsDefault)?.Id
    };

    private static ContentIdeaListItem ToListItem(Question question) =>
        new(
            question.Id,
            string.IsNullOrWhiteSpace(question.Text)
                ? question.RawInput
                : question.Text,
            question.Status,
            question.Priority,
            question.TargetKind,
            question.Category,
            question.CreatedAt);

    private static ContentIdeaDetails ToDetails(Question question)
    {
        var generated = question.Cluster?.GeneratedVideos
            .OrderByDescending(item => item.CreatedAt)
            .FirstOrDefault();
        return new ContentIdeaDetails(
            question.Id,
            question.RawInput,
            question.Text,
            question.ProvisionalTitle,
            question.Subject,
            question.Category,
            question.Approach,
            question.Hook,
            ReadList(question.MainPointsJson),
            ReadList(question.KeywordsJson),
            ReadList(question.SearchTermsJson),
            question.SuggestedDurationSeconds,
            question.Complexity,
            question.Priority,
            question.TargetKind,
            question.CharacterId,
            question.Character?.Name ?? "Personagem padrão",
            question.Status,
            question.HasDifferentApproach,
            question.NormalizationProvider,
            question.NormalizationModel,
            question.NormalizationInputTokens ?? 0,
            question.NormalizationOutputTokens ?? 0,
            question.NormalizationEstimatedCost,
            question.NormalizationProcessingMilliseconds,
            question.ProcessingError,
            question.CreatedBy,
            question.CreatedAt,
            question.UpdatedAt,
            generated?.ProjectId,
            generated?.Publications
                .OrderByDescending(item => item.PublishedAt)
                .Select(item => item.Url)
                .FirstOrDefault());
    }

    private static IReadOnlyList<string> ReadList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<string[]>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string UserMessage(Exception exception) =>
        exception is ProviderException provider
            ? provider.UserMessage
            : exception.Message;
}

public sealed class CreateIdeaInput
{
    public string Idea { get; set; } = "";

    public Guid? CharacterId { get; set; }
    public ContentPriority Priority { get; set; } = ContentPriority.Normal;
    public ProjectKind Kind { get; set; } = ProjectKind.YouTubeShort;
    public bool GenerateNow { get; set; }
    public Guid IdempotencyKey { get; set; } = Guid.NewGuid();
}

public sealed class EditIdeaInput
{
    public string Idea { get; set; } = "";

    public Guid? CharacterId { get; set; }
    public ContentPriority Priority { get; set; } = ContentPriority.Normal;
    public ProjectKind Kind { get; set; } = ProjectKind.YouTubeShort;
}

public sealed record ContentIdeaListItem(
    Guid Id,
    string Question,
    QuestionStatus Status,
    ContentPriority Priority,
    ProjectKind Kind,
    string? Category,
    DateTimeOffset CreatedAt);

public sealed record ContentIdeaDetails(
    Guid Id,
    string RawInput,
    string NormalizedQuestion,
    string? ProvisionalTitle,
    string? Subject,
    string? Category,
    string? Approach,
    string? Hook,
    IReadOnlyList<string> MainPoints,
    IReadOnlyList<string> Keywords,
    IReadOnlyList<string> SearchTerms,
    int? SuggestedDurationSeconds,
    string? Complexity,
    ContentPriority Priority,
    ProjectKind Kind,
    Guid? CharacterId,
    string CharacterName,
    QuestionStatus Status,
    bool HasDifferentApproach,
    string? NormalizationProvider,
    string? NormalizationModel,
    long InputTokens,
    long OutputTokens,
    decimal EstimatedCost,
    long? ProcessingMilliseconds,
    string? Error,
    string? CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    Guid? ProjectId,
    string? PublishedUrl)
{
    public bool CanEdit =>
        ProjectId is null &&
        Status is not QuestionStatus.Selected and
            not QuestionStatus.Answered;

    public bool CanRetryAnalysis =>
        ProjectId is null &&
        (Status == QuestionStatus.Failed ||
         Status == QuestionStatus.Analyzing &&
         UpdatedAt < DateTimeOffset.UtcNow.AddMinutes(-2));
}
