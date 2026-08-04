using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Web.Pages.EditorialQueue;

public sealed class IndexModel(
    VideoMakerDbContext db,
    IManualContentIdeaService ideas,
    IShortsAutomationService automation,
    IYouTubeService youTube,
    IOptions<EditorialQueueOptions> options,
    IOptions<LongFormGenerationOptions> longFormOptions) : PageModel
{
    public EditorialQueueOptions Options { get; } = options.Value;
    public bool LongFormEnabled { get; } = longFormOptions.Value.Enabled;

    [BindProperty]
    public EditorialBatchInput Input { get; set; } = new();

    public IReadOnlyList<Character> Characters { get; private set; } = [];
    public IReadOnlyList<EditorialQuestionListItem> Questions
    {
        get;
        private set;
    } = [];

    public YouTubeConnectedAccount? YouTubeAccount { get; private set; }
    public int ReservedToday { get; private set; }
    public int PublishedToday { get; private set; }
    public int RemainingToday =>
        Math.Max(0, Options.MaxPublicationsPerDay - ReservedToday);
    public string? OperationMessage { get; private set; }
    public bool OperationFailed { get; private set; }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        Input = NewInput();
    }

    public async Task<IActionResult> OnPostAddAsync(
        CancellationToken cancellationToken)
    {
        await LoadCharactersAsync(cancellationToken);
        var questions = ParseQuestions(Input.Questions);
        if (questions.Count == 0)
        {
            OperationFailed = true;
            OperationMessage =
                "Informe ao menos uma pergunta, usando uma linha para cada item.";
            await LoadAsync(cancellationToken, loadCharacters: false);
            return Page();
        }

        if (questions.Count > Options.MaxQuestionsPerBatch)
        {
            OperationFailed = true;
            OperationMessage =
                $"Envie no máximo {Options.MaxQuestionsPerBatch} perguntas por vez.";
            await LoadAsync(cancellationToken, loadCharacters: false);
            return Page();
        }

        if (Input.Kind == ProjectKind.LongForm && !LongFormEnabled)
        {
            OperationFailed = true;
            OperationMessage =
                "A geração de vídeos longos está desativada na configuração.";
            await LoadAsync(cancellationToken, loadCharacters: false);
            return Page();
        }

        var added = 0;
        var blocked = new List<string>();
        foreach (var question in questions)
        {
            try
            {
                var result = await ideas.CreateAsync(
                    new CreateManualContentIdeaRequest(
                        question,
                        Input.CharacterId,
                        Input.Priority,
                        GenerateNow: false,
                        Guid.NewGuid(),
                        User.Identity?.Name ?? "administrador local",
                        Input.Kind,
                        ContentSource.EditorialQueue,
                        RejectDuplicates: true,
                        DeferAnalysis: true),
                    cancellationToken);
                if (result.QuestionId == Guid.Empty)
                {
                    blocked.Add(
                        result.Message ??
                        "A pergunta foi bloqueada por duplicidade.");
                }
                else
                {
                    added++;
                }
            }
            catch (Exception exception)
            {
                blocked.Add($"{question}: {UserMessage(exception)}");
            }
        }

        OperationFailed = added == 0 && blocked.Count > 0;
        OperationMessage = BuildResultMessage(added, blocked);
        Input = NewInput();
        ModelState.Clear();
        await LoadAsync(cancellationToken, loadCharacters: false);
        return Page();
    }

    public async Task<IActionResult> OnPostRunAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            if (!Options.Enabled)
            {
                throw new InvalidOperationException(
                    "A fila automática está desativada. Defina " +
                    "EditorialQueue:Enabled=true e reinicie o worker.");
            }

            var analyzed =
                await ideas.AnalyzePendingEditorialQuestionsAsync(
                    Options.MaxQuestionsPerBatch,
                    cancellationToken);
            var queued = await automation.QueueEditorialQuestionsAsync(
                cancellationToken);
            var advanced = await automation.AdvanceJobsAsync(
                cancellationToken);
            OperationMessage =
                $"Ciclo executado: {analyzed} analisada(s), " +
                $"{queued} reservada(s) e {advanced} etapa(s) avançada(s).";
        }
        catch (Exception exception)
        {
            OperationFailed = true;
            OperationMessage = UserMessage(exception);
        }

        await LoadAsync(cancellationToken);
        Input = NewInput();
        return Page();
    }

    private async Task LoadAsync(
        CancellationToken cancellationToken,
        bool loadCharacters = true)
    {
        if (loadCharacters)
        {
            await LoadCharactersAsync(cancellationToken);
        }

        var today = DateTimeOffset.UtcNow.Date;
        var tomorrow = today.AddDays(1);
        ReservedToday = await db.GeneratedVideos.CountAsync(
            item =>
                item.Source == ContentSource.EditorialQueue &&
                item.CreatedAt >= today &&
                item.CreatedAt < tomorrow &&
                item.Status != GeneratedVideoStatus.Failed,
            cancellationToken);
        PublishedToday = await db.GeneratedVideos.CountAsync(
            item =>
                item.Source == ContentSource.EditorialQueue &&
                item.PublishedAt >= today &&
                item.PublishedAt < tomorrow,
            cancellationToken);
        var entities = await db.Questions
            .AsNoTracking()
            .Include(item => item.Character)
            .Include(item => item.Cluster)
                .ThenInclude(item => item!.GeneratedVideos)
                    .ThenInclude(item => item.Project)
            .Include(item => item.Cluster)
                .ThenInclude(item => item!.GeneratedVideos)
                    .ThenInclude(item => item.Publications)
            .Where(item => item.Source == ContentSource.EditorialQueue)
            .OrderByDescending(item => item.CreatedAt)
            .Take(200)
            .ToListAsync(cancellationToken);
        Questions = entities.Select(ToListItem).ToArray();

        if (await youTube.IsConnectedAsync(cancellationToken))
        {
            YouTubeAccount = await youTube.GetConnectedAccountAsync(
                cancellationToken);
        }
    }

    private async Task LoadCharactersAsync(
        CancellationToken cancellationToken)
    {
        Characters = await db.Characters
            .AsNoTracking()
            .Where(item => item.IsActive)
            .OrderByDescending(item => item.IsDefault)
            .ThenBy(item => item.Name)
            .ToListAsync(cancellationToken);
    }

    private EditorialBatchInput NewInput() => new()
    {
        Kind = Options.DefaultKind,
        Priority = ContentPriority.Normal,
        CharacterId = Characters
            .FirstOrDefault(item => item.IsDefault)?.Id
    };

    private static IReadOnlyList<string> ParseQuestions(string input) =>
        input
            .Replace("\r", "", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(item => item.Trim())
            .Select(item => item.TrimStart(
                ' ', '\t', '-', '*', '•'))
            .Select(RemoveNumberPrefix)
            .Where(item => item.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static string RemoveNumberPrefix(string value)
    {
        var separator = value.IndexOfAny(['.', ')']);
        if (separator is <= 0 or > 3 ||
            !value[..separator].All(char.IsDigit))
        {
            return value;
        }

        return value[(separator + 1)..].TrimStart();
    }

    private static EditorialQuestionListItem ToListItem(Question question)
    {
        var generated = question.Cluster?.GeneratedVideos
            .Where(item =>
                item.Source == ContentSource.EditorialQueue &&
                item.Kind == question.TargetKind)
            .OrderByDescending(item => item.CreatedAt)
            .FirstOrDefault();
        var publication = generated?.Publications
            .Where(item => item.Status == PublicationStatus.Published)
            .OrderByDescending(item => item.PublishedAt)
            .FirstOrDefault();
        return new EditorialQuestionListItem(
            question.Id,
            string.IsNullOrWhiteSpace(question.Text)
                ? question.RawInput
                : question.Text,
            question.ProvisionalTitle,
            question.TargetKind,
            question.Priority,
            question.Status,
            generated?.Status,
            question.Character?.Name ?? "Personagem padrão",
            question.ProcessingError,
            question.CreatedAt,
            generated?.ProjectId,
            publication?.Url ?? generated?.YouTubeUrl);
    }

    private static string BuildResultMessage(
        int added,
        IReadOnlyList<string> blocked)
    {
        var accepted =
            $"{added} pergunta(s) cadastrada(s) para análise automática.";
        if (blocked.Count == 0)
        {
            return accepted;
        }

        var details = string.Join(
            " ",
            blocked.Take(3));
        var remainder = blocked.Count > 3
            ? $" Mais {blocked.Count - 3} item(ns) foram bloqueados."
            : "";
        return $"{accepted} {blocked.Count} bloqueada(s). {details}{remainder}";
    }

    private static string UserMessage(Exception exception) =>
        exception is ProviderException provider
            ? provider.UserMessage
            : exception.Message;
}

public sealed class EditorialBatchInput
{
    public string Questions { get; set; } = "";
    public Guid? CharacterId { get; set; }
    public ProjectKind Kind { get; set; } = ProjectKind.Standard;
    public ContentPriority Priority { get; set; } = ContentPriority.Normal;
}

public sealed record EditorialQuestionListItem(
    Guid Id,
    string Question,
    string? ProvisionalTitle,
    ProjectKind Kind,
    ContentPriority Priority,
    QuestionStatus QuestionStatus,
    GeneratedVideoStatus? VideoStatus,
    string CharacterName,
    string? Error,
    DateTimeOffset CreatedAt,
    Guid? ProjectId,
    string? YouTubeUrl);
