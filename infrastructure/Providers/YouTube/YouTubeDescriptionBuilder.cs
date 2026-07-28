using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public static partial class YouTubeDescriptionBuilder
{
    public const string FixedCallToAction =
        """
        💬 Tem uma pergunta que merece vídeo?

        Comenta usando a hashtag #InaêResponde! As perguntas serão analisadas e, se a sua for interessante e ainda não tiver sido respondida, ela pode virar um vídeo novo em poucos minutos.

        Serão publicados até 6 vídeos por dia, então fica de olho porque a próxima resposta pode ser para você 👀

        👇 Manda sua pergunta nos comentários com #InaêResponde
        """;

    private static readonly HashSet<string> StopWords =
        new(StringComparer.Ordinal)
        {
            "a", "ao", "aos", "as", "como", "da", "das", "de", "do",
            "dos", "e", "ela", "ele", "em", "entre", "essa", "esse",
            "esta", "este", "isso", "na", "nas", "no", "nos", "o",
            "os", "para", "pela", "pelo", "por", "porque", "qual",
            "quando", "que", "quem", "sera", "sobre", "uma", "voce"
        };

    public static string Build(VideoProject project)
    {
        var summary = FirstNonEmpty(
            project.Script?.YouTubeDescription,
            project.Script?.Hook,
            $"Inaê responde: {project.OriginalQuestion}");
        summary = TruncateAtWord(
            WhitespaceRegex().Replace(summary.Trim(), " "),
            280);

        return string.Join(
            "\n\n",
            summary,
            string.Join(' ', BuildHashtags(project)),
            FixedCallToAction);
    }

    private static IReadOnlyList<string> BuildHashtags(
        VideoProject project)
    {
        var hashtags = new List<string>();
        AddHashtag(hashtags, "#InaêResponde");

        foreach (Match match in HashtagRegex().Matches(
                     project.Script?.YouTubeHashtags ?? ""))
        {
            AddHashtag(hashtags, match.Value);
        }

        var topic = $"{project.Script?.Title} {project.OriginalQuestion}";
        foreach (Match match in WordRegex().Matches(topic))
        {
            var value = match.Value;
            var key = NormalizeKey(value);
            if (value.Length < 4 || StopWords.Contains(key))
            {
                continue;
            }

            AddHashtag(
                hashtags,
                $"#{char.ToUpper(value[0], CultureInfo.GetCultureInfo("pt-BR"))}" +
                value[1..]);
            if (hashtags.Count >= 4)
            {
                break;
            }
        }

        AddHashtag(hashtags, "#Educação");
        if (project.Kind == ProjectKind.YouTubeShort)
        {
            AddHashtag(hashtags, "#Shorts");
        }

        return hashtags.Take(6).ToArray();
    }

    private static void AddHashtag(
        ICollection<string> hashtags,
        string candidate)
    {
        var match = HashtagRegex().Match(candidate.Trim());
        if (!match.Success || match.Index != 0 ||
            match.Length != candidate.Trim().Length)
        {
            return;
        }

        var canonical = NormalizeKey(match.Value) == "inaeresponde"
            ? "#InaêResponde"
            : match.Value;
        if (!hashtags.Any(item =>
                NormalizeKey(item) == NormalizeKey(canonical)))
        {
            hashtags.Add(canonical);
        }
    }

    private static string FirstNonEmpty(params string?[] values) =>
        values.First(value => !string.IsNullOrWhiteSpace(value))!.Trim();

    private static string TruncateAtWord(string value, int maximumLength)
    {
        if (value.Length <= maximumLength)
        {
            return value;
        }

        var candidate = value[..(maximumLength - 1)].TrimEnd();
        var lastSpace = candidate.LastIndexOf(' ');
        if (lastSpace >= maximumLength / 2)
        {
            candidate = candidate[..lastSpace].TrimEnd();
        }

        return $"{candidate}…";
    }

    private static string NormalizeKey(string value)
    {
        var decomposed = value.TrimStart('#')
            .ToLowerInvariant()
            .Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) !=
                UnicodeCategory.NonSpacingMark &&
                (char.IsLetterOrDigit(character) || character == '_'))
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    [GeneratedRegex(@"#[\p{L}\p{N}_]+")]
    private static partial Regex HashtagRegex();

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex WordRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
