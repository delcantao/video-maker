using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VideoMaker.Infrastructure.DB.Migrations
{
    /// <inheritdoc />
    public partial class SeedGpt56SolPricing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                INSERT INTO "ApiPrices"
                    ("Id", "Provider", "Model", "Operation", "Resolution",
                     "IncludesAudio", "Unit", "InputTokenPricePerMillion",
                     "CachedInputTokenPricePerMillion",
                     "OutputTokenPricePerMillion", "UnitPrice", "Currency",
                     "EffectiveFrom", "SourceUrl", "Notes", "CreatedAt")
                VALUES
                    ('10000000-0000-0000-0000-000000000103', 'OpenAI', 'gpt-5.6-sol', 'generate_script', NULL, NULL,
                     'million_tokens', 5.00, 0.50, 30.00, NULL, 'USD',
                     TIMESTAMPTZ '2026-07-28 00:00:00+00',
                     'https://developers.openai.com/api/docs/models/gpt-5.6-sol',
                     'Preço público Standard de contexto curto por 1 milhão de tokens, consultado em 2026-07-28. Entradas acima de 272 mil tokens, cache write, Batch, Priority e acréscimo regional não estão incluídos.',
                     TIMESTAMPTZ '2026-07-28 00:00:00+00'),
                    ('10000000-0000-0000-0000-000000000104', 'OpenAI', 'gpt-5.6-sol', 'generate_scenes', NULL, NULL,
                     'million_tokens', 5.00, 0.50, 30.00, NULL, 'USD',
                     TIMESTAMPTZ '2026-07-28 00:00:00+00',
                     'https://developers.openai.com/api/docs/models/gpt-5.6-sol',
                     'Preço público Standard de contexto curto por 1 milhão de tokens, consultado em 2026-07-28. Entradas acima de 272 mil tokens, cache write, Batch, Priority e acréscimo regional não estão incluídos.',
                     TIMESTAMPTZ '2026-07-28 00:00:00+00');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                UPDATE "VideoApiUsages"
                SET
                    "PriceVersionId" = NULL,
                    "EstimatedCost" = NULL,
                    "MarginalCost" = NULL,
                    "AllocatedCost" = NULL,
                    "CostStatus" = 'Unknown',
                    "UpdatedAt" = CURRENT_TIMESTAMP
                WHERE "PriceVersionId" IN (
                    '10000000-0000-0000-0000-000000000103',
                    '10000000-0000-0000-0000-000000000104');

                DELETE FROM "ApiPrices"
                WHERE "Id" IN (
                    '10000000-0000-0000-0000-000000000103',
                    '10000000-0000-0000-0000-000000000104');
                """);
        }
    }
}
