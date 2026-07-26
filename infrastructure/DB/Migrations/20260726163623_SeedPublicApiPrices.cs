using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VideoMaker.Infrastructure.DB.Migrations
{
    /// <inheritdoc />
    public partial class SeedPublicApiPrices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                UPDATE "ApiPrices"
                SET
                    "InputTokenPricePerMillion" = 0.05,
                    "CachedInputTokenPricePerMillion" = 0.005,
                    "OutputTokenPricePerMillion" = 0.40,
                    "SourceUrl" = 'https://developers.openai.com/api/docs/models/gpt-5-nano',
                    "Notes" = 'Preço público Standard por 1 milhão de tokens, consultado em 2026-07-26. A linha também se aplica aos snapshots datados do alias.',
                    "Unit" = 'million_tokens'
                WHERE "Id" IN (
                    '10000000-0000-0000-0000-000000000001',
                    '10000000-0000-0000-0000-000000000002',
                    '10000000-0000-0000-0000-000000000003');

                UPDATE "ApiPrices"
                SET
                    "InputTokenPricePerMillion" = 5.00,
                    "CachedInputTokenPricePerMillion" = 1.25,
                    "OutputTokenPricePerMillion" = 30.00,
                    "SourceUrl" = 'https://developers.openai.com/api/docs/pricing',
                    "Notes" = 'Preço público Standard do GPT Image 2, consultado em 2026-07-26. Entrada é o texto do prompt; saída corresponde aos tokens de imagem retornados pela API.',
                    "Unit" = 'million_tokens'
                WHERE "Id" = '10000000-0000-0000-0000-000000000004';

                UPDATE "ApiPrices"
                SET
                    "UnitPrice" = 0.0001,
                    "SourceUrl" = 'https://elevenlabs.io/pricing/api',
                    "Notes" = 'Preço público PAYG de US$ 0,10 por 1.000 caracteres, consultado em 2026-07-26. Um crédito medido no header character-cost equivale ao consumo faturável desta família.',
                    "Unit" = 'credit'
                WHERE "Id" = '20000000-0000-0000-0000-000000000001';

                UPDATE "ApiPrices"
                SET
                    "Model" = 'viduq2',
                    "UnitPrice" = 0.005,
                    "SourceUrl" = 'https://platform.vidu.com/docs/pricing',
                    "Notes" = 'Preço público de US$ 0,005 por crédito, consultado em 2026-07-26. O custo final usa os créditos devolvidos pela API.',
                    "Unit" = 'credit'
                WHERE "Id" = '30000000-0000-0000-0000-000000000001';

                UPDATE "ApiPrices"
                SET
                    "UnitPrice" = 0.005,
                    "SourceUrl" = 'https://platform.vidu.com/docs/pricing',
                    "Notes" = 'Preço público de US$ 0,005 por crédito, consultado em 2026-07-26. O custo final usa os créditos devolvidos pela API.',
                    "Unit" = 'credit'
                WHERE "Id" = '30000000-0000-0000-0000-000000000002';

                UPDATE "ApiPrices"
                SET
                    "Resolution" = '1080p',
                    "IncludesAudio" = FALSE,
                    "UnitPrice" = 0.20,
                    "SourceUrl" = 'https://cloud.google.com/vertex-ai/generative-ai/pricing',
                    "Notes" = 'Preço público Standard do Veo 3.1 por segundo de vídeo sem áudio, consultado em 2026-07-26.',
                    "Unit" = 'second'
                WHERE "Id" IN (
                    '40000000-0000-0000-0000-000000000001',
                    '40000000-0000-0000-0000-000000000002');

                INSERT INTO "ApiPrices"
                    ("Id", "Provider", "Model", "Operation", "Resolution",
                     "IncludesAudio", "Unit", "InputTokenPricePerMillion",
                     "CachedInputTokenPricePerMillion",
                     "OutputTokenPricePerMillion", "UnitPrice", "Currency",
                     "EffectiveFrom", "SourceUrl", "Notes", "CreatedAt")
                VALUES
                    ('10000000-0000-0000-0000-000000000101', 'OpenAI', 'gpt-5.6-terra', 'generate_script', NULL, NULL,
                     'million_tokens', 2.50, 0.25, 15.00, NULL, 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00',
                     'https://developers.openai.com/api/docs/models/gpt-5.6-terra',
                     'Preço público Standard de contexto curto por 1 milhão de tokens, consultado em 2026-07-26. Contexto longo, cache write, Batch, Priority e acréscimo regional não estão incluídos.',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00'),
                    ('10000000-0000-0000-0000-000000000102', 'OpenAI', 'gpt-5.6-terra', 'generate_scenes', NULL, NULL,
                     'million_tokens', 2.50, 0.25, 15.00, NULL, 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00',
                     'https://developers.openai.com/api/docs/models/gpt-5.6-terra',
                     'Preço público Standard de contexto curto por 1 milhão de tokens, consultado em 2026-07-26. Contexto longo, cache write, Batch, Priority e acréscimo regional não estão incluídos.',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00'),
                    ('20000000-0000-0000-0000-000000000002', 'ElevenLabs', 'eleven_multilingual_v2', 'text_to_speech', NULL, NULL,
                     'credit', NULL, NULL, NULL, 0.0001, 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00',
                     'https://elevenlabs.io/pricing/api',
                     'Preço público PAYG de US$ 0,10 por 1.000 caracteres, consultado em 2026-07-26. Um caractere do Multilingual v2 consome um crédito.',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00'),
                    ('40000000-0000-0000-0000-000000000101', 'GoogleVeo', 'veo-3.1-generate-001', 'text_to_video', '720p', FALSE,
                     'second', NULL, NULL, NULL, 0.20, 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00',
                     'https://cloud.google.com/vertex-ai/generative-ai/pricing',
                     'Preço público Standard do Veo 3.1 por segundo de vídeo sem áudio, consultado em 2026-07-26.',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00'),
                    ('40000000-0000-0000-0000-000000000102', 'GoogleVeo', 'veo-3.1-generate-001', 'text_to_video', '720p', TRUE,
                     'second', NULL, NULL, NULL, 0.40, 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00',
                     'https://cloud.google.com/vertex-ai/generative-ai/pricing',
                     'Preço público Standard do Veo 3.1 por segundo de vídeo com áudio, consultado em 2026-07-26.',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00'),
                    ('40000000-0000-0000-0000-000000000103', 'GoogleVeo', 'veo-3.1-generate-001', 'text_to_video', '1080p', TRUE,
                     'second', NULL, NULL, NULL, 0.40, 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00',
                     'https://cloud.google.com/vertex-ai/generative-ai/pricing',
                     'Preço público Standard do Veo 3.1 por segundo de vídeo com áudio, consultado em 2026-07-26.',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00'),
                    ('40000000-0000-0000-0000-000000000104', 'GoogleVeo', 'veo-3.1-generate-001', 'image_to_video', '720p', FALSE,
                     'second', NULL, NULL, NULL, 0.20, 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00',
                     'https://cloud.google.com/vertex-ai/generative-ai/pricing',
                     'Preço público Standard do Veo 3.1 por segundo de vídeo sem áudio, consultado em 2026-07-26.',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00'),
                    ('40000000-0000-0000-0000-000000000105', 'GoogleVeo', 'veo-3.1-generate-001', 'image_to_video', '720p', TRUE,
                     'second', NULL, NULL, NULL, 0.40, 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00',
                     'https://cloud.google.com/vertex-ai/generative-ai/pricing',
                     'Preço público Standard do Veo 3.1 por segundo de vídeo com áudio, consultado em 2026-07-26.',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00'),
                    ('40000000-0000-0000-0000-000000000106', 'GoogleVeo', 'veo-3.1-generate-001', 'image_to_video', '1080p', TRUE,
                     'second', NULL, NULL, NULL, 0.40, 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00',
                     'https://cloud.google.com/vertex-ai/generative-ai/pricing',
                     'Preço público Standard do Veo 3.1 por segundo de vídeo com áudio, consultado em 2026-07-26.',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00');

                WITH "RankedPrices" AS (
                    SELECT
                        usage."Id" AS "UsageId",
                        price."Id" AS "PriceId",
                        price."Currency",
                        usage."Provider",
                        usage."InputTokens",
                        usage."CachedInputTokens",
                        usage."OutputTokens",
                        usage."CreditsUsed",
                        usage."GeneratedSeconds",
                        usage."GeneratedItems",
                        price."InputTokenPricePerMillion",
                        price."CachedInputTokenPricePerMillion",
                        price."OutputTokenPricePerMillion",
                        price."UnitPrice",
                        ROW_NUMBER() OVER (
                            PARTITION BY usage."Id"
                            ORDER BY
                                CASE WHEN price."Model" = usage."Model" THEN 1 ELSE 0 END DESC,
                                CASE WHEN price."Resolution" IS NOT NULL THEN 1 ELSE 0 END DESC,
                                CASE WHEN price."IncludesAudio" IS NOT NULL THEN 1 ELSE 0 END DESC,
                                price."EffectiveFrom" DESC) AS "Rank"
                    FROM "VideoApiUsages" usage
                    JOIN "ApiPrices" price
                      ON price."Provider" = usage."Provider"
                     AND price."Operation" = usage."Operation"
                     AND (
                            price."Model" = usage."Model"
                            OR (
                                usage."Provider" = 'OpenAI'
                                AND usage."Model" = 'gpt-5-nano-2025-08-07'
                                AND price."Model" = 'gpt-5-nano'))
                     AND price."EffectiveFrom" <= usage."StartedAt"
                     AND (
                            price."EffectiveTo" IS NULL
                            OR price."EffectiveTo" > usage."StartedAt")
                     AND (
                            price."Resolution" IS NULL
                            OR LOWER(price."Resolution") =
                               LOWER(usage."Resolution"))
                     AND (
                            price."IncludesAudio" IS NULL
                            OR price."IncludesAudio" =
                               usage."IncludesAudio")
                    WHERE usage."CostStatus" = 'Unknown'
                ),
                "CalculatedCosts" AS (
                    SELECT
                        matched."UsageId",
                        matched."PriceId",
                        matched."Currency",
                        CASE
                            WHEN matched."Provider" = 'OpenAI'
                                 AND (
                                    matched."InputTokens" IS NOT NULL
                                    OR matched."CachedInputTokens" IS NOT NULL
                                    OR matched."OutputTokens" IS NOT NULL)
                                THEN
                                GREATEST(
                                    COALESCE(matched."InputTokens", 0) -
                                    COALESCE(matched."CachedInputTokens", 0),
                                    0) / 1000000.0 *
                                    matched."InputTokenPricePerMillion" +
                                GREATEST(
                                    COALESCE(matched."CachedInputTokens", 0),
                                    0) / 1000000.0 *
                                    matched."CachedInputTokenPricePerMillion" +
                                GREATEST(
                                    COALESCE(matched."OutputTokens", 0),
                                    0) / 1000000.0 *
                                    matched."OutputTokenPricePerMillion"
                            WHEN matched."Provider" IN ('ElevenLabs', 'Vidu')
                                 AND matched."CreditsUsed" IS NOT NULL
                                THEN GREATEST(
                                    COALESCE(matched."CreditsUsed", 0),
                                    0) * matched."UnitPrice"
                            WHEN matched."Provider" = 'GoogleVeo'
                                 AND matched."GeneratedSeconds" IS NOT NULL
                                THEN GREATEST(
                                    COALESCE(matched."GeneratedSeconds", 0),
                                    0) *
                                    GREATEST(
                                        COALESCE(matched."GeneratedItems", 1),
                                        1) *
                                    matched."UnitPrice"
                            ELSE NULL
                        END AS "Cost"
                    FROM "RankedPrices" matched
                    WHERE matched."Rank" = 1
                )
                UPDATE "VideoApiUsages" usage
                SET
                    "PriceVersionId" = calculated."PriceId",
                    "Currency" = calculated."Currency",
                    "EstimatedCost" = calculated."Cost",
                    "MarginalCost" = calculated."Cost",
                    "AllocatedCost" = calculated."Cost",
                    "CostStatus" = CASE
                        WHEN calculated."Cost" = 0 THEN 'NoCharge'
                        ELSE 'Estimated'
                    END,
                    "UpdatedAt" = CURRENT_TIMESTAMP
                FROM "CalculatedCosts" calculated
                WHERE usage."Id" = calculated."UsageId"
                  AND calculated."Cost" IS NOT NULL;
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
                    '10000000-0000-0000-0000-000000000001',
                    '10000000-0000-0000-0000-000000000002',
                    '10000000-0000-0000-0000-000000000003',
                    '10000000-0000-0000-0000-000000000004',
                    '10000000-0000-0000-0000-000000000101',
                    '10000000-0000-0000-0000-000000000102',
                    '20000000-0000-0000-0000-000000000001',
                    '20000000-0000-0000-0000-000000000002',
                    '30000000-0000-0000-0000-000000000001',
                    '30000000-0000-0000-0000-000000000002',
                    '40000000-0000-0000-0000-000000000001',
                    '40000000-0000-0000-0000-000000000002',
                    '40000000-0000-0000-0000-000000000101',
                    '40000000-0000-0000-0000-000000000102',
                    '40000000-0000-0000-0000-000000000103',
                    '40000000-0000-0000-0000-000000000104',
                    '40000000-0000-0000-0000-000000000105',
                    '40000000-0000-0000-0000-000000000106');

                DELETE FROM "ApiPrices"
                WHERE "Id" IN (
                    '10000000-0000-0000-0000-000000000101',
                    '10000000-0000-0000-0000-000000000102',
                    '20000000-0000-0000-0000-000000000002',
                    '40000000-0000-0000-0000-000000000101',
                    '40000000-0000-0000-0000-000000000102',
                    '40000000-0000-0000-0000-000000000103',
                    '40000000-0000-0000-0000-000000000104',
                    '40000000-0000-0000-0000-000000000105',
                    '40000000-0000-0000-0000-000000000106');

                UPDATE "ApiPrices"
                SET
                    "InputTokenPricePerMillion" = NULL,
                    "CachedInputTokenPricePerMillion" = NULL,
                    "OutputTokenPricePerMillion" = NULL,
                    "UnitPrice" = NULL,
                    "SourceUrl" = 'https://openai.com/api/pricing/',
                    "Notes" = 'PLACEHOLDER: preencha os preços oficiais antes de usar estimativas.'
                WHERE "Id" IN (
                    '10000000-0000-0000-0000-000000000001',
                    '10000000-0000-0000-0000-000000000002',
                    '10000000-0000-0000-0000-000000000003');

                UPDATE "ApiPrices"
                SET
                    "Unit" = 'image',
                    "InputTokenPricePerMillion" = NULL,
                    "CachedInputTokenPricePerMillion" = NULL,
                    "OutputTokenPricePerMillion" = NULL,
                    "UnitPrice" = NULL,
                    "SourceUrl" = 'https://openai.com/api/pricing/',
                    "Notes" = 'PLACEHOLDER: configure uma linha por resolução/qualidade quando o preço oficial aplicável for confirmado.'
                WHERE "Id" = '10000000-0000-0000-0000-000000000004';

                UPDATE "ApiPrices"
                SET
                    "UnitPrice" = NULL,
                    "Notes" = 'PLACEHOLDER: configure o preço oficial aplicável.'
                WHERE "Id" IN (
                    '20000000-0000-0000-0000-000000000001',
                    '30000000-0000-0000-0000-000000000001',
                    '30000000-0000-0000-0000-000000000002',
                    '40000000-0000-0000-0000-000000000001',
                    '40000000-0000-0000-0000-000000000002');

                UPDATE "ApiPrices"
                SET "Model" = 'viduq2-turbo'
                WHERE "Id" = '30000000-0000-0000-0000-000000000001';

                UPDATE "ApiPrices"
                SET
                    "Resolution" = NULL,
                    "IncludesAudio" = NULL
                WHERE "Id" IN (
                    '40000000-0000-0000-0000-000000000001',
                    '40000000-0000-0000-0000-000000000002');
                """);
        }
    }
}
