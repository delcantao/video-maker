using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VideoMaker.Infrastructure.DB.Migrations
{
    /// <inheritdoc />
    public partial class SeedGoogleTtsPricing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                INSERT INTO "ApiPrices"
                    ("Id", "Provider", "Model", "Operation", "Resolution",
                     "IncludesAudio", "Unit", "UnitPrice", "Currency",
                     "EffectiveFrom", "SourceUrl", "Notes", "CreatedAt")
                VALUES
                    ('50000000-0000-0000-0000-000000000001', 'GoogleTTS', 'Standard', 'text_to_speech', NULL, NULL,
                     'character', 0.000004, 'USD',
                     TIMESTAMPTZ '2026-07-30 00:00:00+00',
                     'https://cloud.google.com/text-to-speech/pricing',
                     'Preço público após a franquia mensal: US$ 4 por 1 milhão de caracteres. Consultado em 2026-07-31; a franquia gratuita não é descontada da estimativa local.',
                     TIMESTAMPTZ '2026-07-30 00:00:00+00'),
                    ('50000000-0000-0000-0000-000000000002', 'GoogleTTS', 'WaveNet', 'text_to_speech', NULL, NULL,
                     'character', 0.000004, 'USD',
                     TIMESTAMPTZ '2026-07-30 00:00:00+00',
                     'https://cloud.google.com/text-to-speech/pricing',
                     'Preço público após a franquia mensal: US$ 4 por 1 milhão de caracteres. Consultado em 2026-07-31; a franquia gratuita não é descontada da estimativa local.',
                     TIMESTAMPTZ '2026-07-30 00:00:00+00'),
                    ('50000000-0000-0000-0000-000000000003', 'GoogleTTS', 'Neural2', 'text_to_speech', NULL, NULL,
                     'character', 0.000016, 'USD',
                     TIMESTAMPTZ '2026-07-30 00:00:00+00',
                     'https://cloud.google.com/text-to-speech/pricing',
                     'Preço público após a franquia mensal: US$ 16 por 1 milhão de caracteres. Consultado em 2026-07-31; a franquia gratuita não é descontada da estimativa local.',
                     TIMESTAMPTZ '2026-07-30 00:00:00+00'),
                    ('50000000-0000-0000-0000-000000000004', 'GoogleTTS', 'Polyglot', 'text_to_speech', NULL, NULL,
                     'character', 0.000016, 'USD',
                     TIMESTAMPTZ '2026-07-30 00:00:00+00',
                     'https://cloud.google.com/text-to-speech/pricing',
                     'Preço público após a franquia mensal: US$ 16 por 1 milhão de caracteres. Consultado em 2026-07-31; a franquia gratuita não é descontada da estimativa local.',
                     TIMESTAMPTZ '2026-07-30 00:00:00+00'),
                    ('50000000-0000-0000-0000-000000000005', 'GoogleTTS', 'Chirp3-HD', 'text_to_speech', NULL, NULL,
                     'character', 0.000030, 'USD',
                     TIMESTAMPTZ '2026-07-30 00:00:00+00',
                     'https://cloud.google.com/text-to-speech/pricing',
                     'Preço público após a franquia mensal: US$ 30 por 1 milhão de caracteres. Consultado em 2026-07-31; a franquia gratuita não é descontada da estimativa local.',
                     TIMESTAMPTZ '2026-07-30 00:00:00+00'),
                    ('50000000-0000-0000-0000-000000000006', 'GoogleTTS', 'Studio', 'text_to_speech', NULL, NULL,
                     'character', 0.000160, 'USD',
                     TIMESTAMPTZ '2026-07-30 00:00:00+00',
                     'https://cloud.google.com/text-to-speech/pricing',
                     'Preço público após a franquia mensal: US$ 160 por 1 milhão de caracteres. Consultado em 2026-07-31; a franquia gratuita não é descontada da estimativa local.',
                     TIMESTAMPTZ '2026-07-30 00:00:00+00')
                ON CONFLICT ("Id") DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DELETE FROM "ApiPrices"
                WHERE "Id" IN (
                    '50000000-0000-0000-0000-000000000001',
                    '50000000-0000-0000-0000-000000000002',
                    '50000000-0000-0000-0000-000000000003',
                    '50000000-0000-0000-0000-000000000004',
                    '50000000-0000-0000-0000-000000000005',
                    '50000000-0000-0000-0000-000000000006');
                """);
        }
    }
}
