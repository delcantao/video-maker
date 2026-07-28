using VideoMaker.Domain;
using VideoMaker.Infrastructure;

namespace VideoMaker.Tests;

public sealed class YouTubeDescriptionBuilderTests
{
    [Fact]
    public void BuildsShortDescriptionWithTopicTagsAndFixedCallToAction()
    {
        var project = new VideoProject
        {
            Kind = ProjectKind.YouTubeShort,
            OriginalQuestion = "Por que o céu parece azul?",
            Script = new Script
            {
                Title = "Por que o céu é azul?",
                Hook = "A luz muda de direção ao atravessar a atmosfera.",
                FullText = new string('x', 2_000),
                YouTubeDescription =
                    "Descubra como a luz e a atmosfera criam o azul do céu.",
                YouTubeHashtags =
                    "#Atmosfera #Ciência #inaeresponde"
            }
        };

        var description = YouTubeDescriptionBuilder.Build(project);

        Assert.StartsWith(
            "Descubra como a luz e a atmosfera criam o azul do céu.",
            description,
            StringComparison.Ordinal);
        Assert.Contains("#InaêResponde", description);
        Assert.Contains("#Atmosfera", description);
        Assert.Contains("#Ciência", description);
        Assert.Contains("#Shorts", description);
        Assert.DoesNotContain(project.Script.FullText, description);
        Assert.EndsWith(
            YouTubeDescriptionBuilder.FixedCallToAction,
            description,
            StringComparison.Ordinal);
    }

    [Fact]
    public void FallsBackToHookAndGeneratesThemeHashtags()
    {
        var project = new VideoProject
        {
            OriginalQuestion = "Como funcionam os cabos submarinos?",
            Script = new Script
            {
                Title = "A internet no fundo do oceano",
                Hook = "A maior parte da internet cruza oceanos por cabos."
            }
        };

        var description = YouTubeDescriptionBuilder.Build(project);

        Assert.StartsWith(project.Script.Hook, description);
        Assert.Contains("#InaêResponde", description);
        Assert.Contains("#Internet", description);
        Assert.Contains("#Educação", description);
        Assert.DoesNotContain("#Shorts", description);
    }
}
