using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VideoMaker.Infrastructure.DB.Migrations
{
    /// <inheritdoc />
    public partial class AddApiCostTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ApiPrices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Model = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Operation = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Resolution = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    IncludesAudio = table.Column<bool>(type: "boolean", nullable: true),
                    Unit = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    InputTokenPricePerMillion = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    CachedInputTokenPricePerMillion = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    OutputTokenPricePerMillion = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    UnitPrice = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    SubscriptionPrice = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    IncludedUnits = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    OverageUnitPrice = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    Currency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    EffectiveFrom = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EffectiveTo = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    SourceUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApiPrices", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "VideoApiUsages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    VideoId = table.Column<Guid>(type: "uuid", nullable: false),
                    SceneId = table.Column<Guid>(type: "uuid", nullable: true),
                    Provider = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Operation = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Model = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    ServiceTier = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    ProviderRequestId = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ProviderTaskId = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IdempotencyKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    CostStatus = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Attempt = table.Column<int>(type: "integer", nullable: false),
                    InputTokens = table.Column<long>(type: "bigint", nullable: true),
                    CachedInputTokens = table.Column<long>(type: "bigint", nullable: true),
                    OutputTokens = table.Column<long>(type: "bigint", nullable: true),
                    CreditsUsed = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    OverageUnits = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    GeneratedSeconds = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    GeneratedItems = table.Column<int>(type: "integer", nullable: true),
                    Resolution = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    IncludesAudio = table.Column<bool>(type: "boolean", nullable: true),
                    RawUsageJson = table.Column<string>(type: "jsonb", nullable: true),
                    ErrorCode = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    EstimatedCost = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    MarginalCost = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    AllocatedCost = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    ReconciledCost = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    Currency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    PriceVersionId = table.Column<Guid>(type: "uuid", nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReconciledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReconciliationSource = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VideoApiUsages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VideoApiUsages_ApiPrices_PriceVersionId",
                        column: x => x.PriceVersionId,
                        principalTable: "ApiPrices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VideoApiUsages_Projects_VideoId",
                        column: x => x.VideoId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_VideoApiUsages_Scenes_SceneId",
                        column: x => x.SceneId,
                        principalTable: "Scenes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApiPrices_Provider_Model_Operation_EffectiveFrom",
                table: "ApiPrices",
                columns: new[] { "Provider", "Model", "Operation", "EffectiveFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_VideoApiUsages_CreatedAt",
                table: "VideoApiUsages",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_VideoApiUsages_IdempotencyKey",
                table: "VideoApiUsages",
                column: "IdempotencyKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VideoApiUsages_PriceVersionId",
                table: "VideoApiUsages",
                column: "PriceVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_VideoApiUsages_Provider",
                table: "VideoApiUsages",
                column: "Provider");

            migrationBuilder.CreateIndex(
                name: "IX_VideoApiUsages_Provider_ProviderRequestId",
                table: "VideoApiUsages",
                columns: new[] { "Provider", "ProviderRequestId" },
                unique: true,
                filter: "\"ProviderRequestId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_VideoApiUsages_Provider_ProviderTaskId",
                table: "VideoApiUsages",
                columns: new[] { "Provider", "ProviderTaskId" },
                unique: true,
                filter: "\"ProviderTaskId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_VideoApiUsages_SceneId",
                table: "VideoApiUsages",
                column: "SceneId");

            migrationBuilder.CreateIndex(
                name: "IX_VideoApiUsages_VideoId",
                table: "VideoApiUsages",
                column: "VideoId");

            migrationBuilder.CreateIndex(
                name: "IX_VideoApiUsages_VideoId_SceneId_Provider_Operation_Attempt",
                table: "VideoApiUsages",
                columns: new[] { "VideoId", "SceneId", "Provider", "Operation", "Attempt" });

            migrationBuilder.Sql(
                """
                INSERT INTO "ApiPrices"
                    ("Id", "Provider", "Model", "Operation", "Unit", "Currency",
                     "EffectiveFrom", "SourceUrl", "Notes", "CreatedAt")
                VALUES
                    ('10000000-0000-0000-0000-000000000001', 'OpenAI', 'gpt-5-nano', 'generate_script', 'million_tokens', 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00', 'https://openai.com/api/pricing/',
                     'PLACEHOLDER: preencha os preços oficiais de entrada, entrada em cache e saída antes de usar estimativas.', TIMESTAMPTZ '2026-07-26 00:00:00+00'),
                    ('10000000-0000-0000-0000-000000000002', 'OpenAI', 'gpt-5-nano', 'generate_scenes', 'million_tokens', 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00', 'https://openai.com/api/pricing/',
                     'PLACEHOLDER: preencha os preços oficiais de entrada, entrada em cache e saída antes de usar estimativas.', TIMESTAMPTZ '2026-07-26 00:00:00+00'),
                    ('10000000-0000-0000-0000-000000000003', 'OpenAI', 'gpt-5-nano', 'generate_thumbnail_title', 'million_tokens', 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00', 'https://openai.com/api/pricing/',
                     'PLACEHOLDER: preencha os preços oficiais de entrada, entrada em cache e saída antes de usar estimativas.', TIMESTAMPTZ '2026-07-26 00:00:00+00'),
                    ('10000000-0000-0000-0000-000000000004', 'OpenAI', 'gpt-image-2', 'generate_thumbnail_background', 'image', 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00', 'https://openai.com/api/pricing/',
                     'PLACEHOLDER: configure uma linha por resolução/qualidade quando o preço oficial aplicável for confirmado.', TIMESTAMPTZ '2026-07-26 00:00:00+00'),
                    ('20000000-0000-0000-0000-000000000001', 'ElevenLabs', 'eleven_v3', 'text_to_speech', 'credit', 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00', 'https://elevenlabs.io/pricing/api',
                     'PLACEHOLDER: configure assinatura, créditos incluídos e eventual excedente do plano contratado.', TIMESTAMPTZ '2026-07-26 00:00:00+00'),
                    ('30000000-0000-0000-0000-000000000001', 'Vidu', 'viduq2-turbo', 'text_to_video', 'credit', 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00', 'https://platform.vidu.com/docs',
                     'PLACEHOLDER: configure o valor efetivo por crédito conforme contrato e modalidade.', TIMESTAMPTZ '2026-07-26 00:00:00+00'),
                    ('30000000-0000-0000-0000-000000000002', 'Vidu', 'viduq2-turbo', 'image_to_video', 'credit', 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00', 'https://platform.vidu.com/docs',
                     'PLACEHOLDER: configure o valor efetivo por crédito conforme contrato e modalidade.', TIMESTAMPTZ '2026-07-26 00:00:00+00'),
                    ('40000000-0000-0000-0000-000000000001', 'GoogleVeo', 'veo-3.1-generate-001', 'text_to_video', 'second', 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00', 'https://cloud.google.com/vertex-ai/generative-ai/pricing',
                     'PLACEHOLDER: configure linhas por resolução e presença de áudio segundo a tabela oficial aplicável.', TIMESTAMPTZ '2026-07-26 00:00:00+00'),
                    ('40000000-0000-0000-0000-000000000002', 'GoogleVeo', 'veo-3.1-generate-001', 'image_to_video', 'second', 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00', 'https://cloud.google.com/vertex-ai/generative-ai/pricing',
                     'PLACEHOLDER: configure linhas por resolução e presença de áudio segundo a tabela oficial aplicável.', TIMESTAMPTZ '2026-07-26 00:00:00+00');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VideoApiUsages");

            migrationBuilder.DropTable(
                name: "ApiPrices");
        }
    }
}
