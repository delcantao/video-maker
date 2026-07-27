using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Pgvector;

#nullable disable

namespace VideoMaker.Infrastructure.DB.Migrations
{
    /// <inheritdoc />
    public partial class AddYouTubeShortsAutomation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:vector", ",,");

            migrationBuilder.Sql(
                """
                INSERT INTO "ApiPrices"
                    ("Id", "Provider", "Model", "Operation", "Unit",
                     "InputTokenPricePerMillion", "Currency",
                     "EffectiveFrom", "SourceUrl", "Notes", "CreatedAt")
                VALUES
                    ('10000000-0000-0000-0000-000000000201',
                     'OpenAI', 'text-embedding-3-small',
                     'generate_embedding', 'million_tokens', 0.02, 'USD',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00',
                     'https://developers.openai.com/api/docs/models/text-embedding-3-small',
                     'Preço público por 1 milhão de tokens de entrada, consultado em 2026-07-26.',
                     TIMESTAMPTZ '2026-07-26 00:00:00+00')
                ON CONFLICT ("Id") DO NOTHING;
                """);

            migrationBuilder.AddColumn<string>(
                name: "AspectRatio",
                table: "Projects",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DesiredDurationSeconds",
                table: "Projects",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GenerationNotes",
                table: "Projects",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "Projects",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Standard");

            migrationBuilder.AddColumn<int>(
                name: "MaxSceneDurationSeconds",
                table: "Projects",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MinSceneDurationSeconds",
                table: "Projects",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OutputHeight",
                table: "Projects",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OutputWidth",
                table: "Projects",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SpeechModel",
                table: "Projects",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TargetSceneCount",
                table: "Projects",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TextModel",
                table: "Projects",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VideoModel",
                table: "Projects",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "QuestionClusters",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ConsolidatedQuestion = table.Column<string>(type: "text", nullable: false),
                    PeopleCount = table.Column<int>(type: "integer", nullable: false),
                    TotalLikes = table.Column<int>(type: "integer", nullable: false),
                    TotalReplies = table.Column<int>(type: "integer", nullable: false),
                    NoveltyScore = table.Column<double>(type: "double precision", nullable: false),
                    RelevanceScore = table.Column<double>(type: "double precision", nullable: false),
                    GeneralInterestScore = table.Column<double>(type: "double precision", nullable: false),
                    Score = table.Column<double>(type: "double precision", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuestionClusters", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GeneratedVideos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    QuestionClusterId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    TextModel = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    EmbeddingModel = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    VoiceModel = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    VideoModel = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    YouTubeVideoId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    YouTubeUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ProcessingSeconds = table.Column<int>(type: "integer", nullable: true),
                    EstimatedCost = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    Currency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    Error = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GeneratedVideos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GeneratedVideos_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_GeneratedVideos_QuestionClusters_QuestionClusterId",
                        column: x => x.QuestionClusterId,
                        principalTable: "QuestionClusters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Questions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ClusterId = table.Column<Guid>(type: "uuid", nullable: true),
                    DuplicateOfQuestionId = table.Column<Guid>(type: "uuid", nullable: true),
                    Text = table.Column<string>(type: "text", nullable: false),
                    NormalizedText = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    RelevanceScore = table.Column<double>(type: "double precision", nullable: false),
                    GeneralInterestScore = table.Column<double>(type: "double precision", nullable: false),
                    DuplicateSimilarity = table.Column<double>(type: "double precision", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Questions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Questions_QuestionClusters_ClusterId",
                        column: x => x.ClusterId,
                        principalTable: "QuestionClusters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Questions_Questions_DuplicateOfQuestionId",
                        column: x => x.DuplicateOfQuestionId,
                        principalTable: "Questions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Publications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    GeneratedVideoId = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ExternalVideoId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Url = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Error = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Publications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Publications_GeneratedVideos_GeneratedVideoId",
                        column: x => x.GeneratedVideoId,
                        principalTable: "GeneratedVideos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VideoGenerationJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    GeneratedVideoId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Step = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    Error = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    AvailableAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VideoGenerationJobs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VideoGenerationJobs_GeneratedVideos_GeneratedVideoId",
                        column: x => x.GeneratedVideoId,
                        principalTable: "GeneratedVideos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Comments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    QuestionId = table.Column<Guid>(type: "uuid", nullable: true),
                    Provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ExternalCommentId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    VideoExternalId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    AuthorName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Text = table.Column<string>(type: "text", nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LikeCount = table.Column<int>(type: "integer", nullable: false),
                    ReplyCount = table.Column<int>(type: "integer", nullable: false),
                    Url = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    RejectionReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Comments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Comments_Questions_QuestionId",
                        column: x => x.QuestionId,
                        principalTable: "Questions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Embeddings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    QuestionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Model = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Dimensions = table.Column<int>(type: "integer", nullable: false),
                    Values = table.Column<Vector>(type: "vector", nullable: false),
                    InputTokens = table.Column<long>(type: "bigint", nullable: false),
                    EstimatedCost = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Embeddings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Embeddings_Questions_QuestionId",
                        column: x => x.QuestionId,
                        principalTable: "Questions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Comments_Provider_ExternalCommentId",
                table: "Comments",
                columns: new[] { "Provider", "ExternalCommentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Comments_QuestionId",
                table: "Comments",
                column: "QuestionId");

            migrationBuilder.CreateIndex(
                name: "IX_Comments_Status_CreatedAt",
                table: "Comments",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Embeddings_QuestionId",
                table: "Embeddings",
                column: "QuestionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GeneratedVideos_ProjectId",
                table: "GeneratedVideos",
                column: "ProjectId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GeneratedVideos_QuestionClusterId",
                table: "GeneratedVideos",
                column: "QuestionClusterId");

            migrationBuilder.CreateIndex(
                name: "IX_GeneratedVideos_Status_CreatedAt",
                table: "GeneratedVideos",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Publications_GeneratedVideoId",
                table: "Publications",
                column: "GeneratedVideoId");

            migrationBuilder.CreateIndex(
                name: "IX_Publications_Provider_ExternalVideoId",
                table: "Publications",
                columns: new[] { "Provider", "ExternalVideoId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_QuestionClusters_Status_Score",
                table: "QuestionClusters",
                columns: new[] { "Status", "Score" });

            migrationBuilder.CreateIndex(
                name: "IX_Questions_ClusterId",
                table: "Questions",
                column: "ClusterId");

            migrationBuilder.CreateIndex(
                name: "IX_Questions_DuplicateOfQuestionId",
                table: "Questions",
                column: "DuplicateOfQuestionId");

            migrationBuilder.CreateIndex(
                name: "IX_VideoGenerationJobs_GeneratedVideoId",
                table: "VideoGenerationJobs",
                column: "GeneratedVideoId");

            migrationBuilder.CreateIndex(
                name: "IX_VideoGenerationJobs_Status_AvailableAt_CreatedAt",
                table: "VideoGenerationJobs",
                columns: new[] { "Status", "AvailableAt", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DELETE FROM "ApiPrices"
                WHERE "Id" =
                    '10000000-0000-0000-0000-000000000201';
                """);

            migrationBuilder.DropTable(
                name: "Comments");

            migrationBuilder.DropTable(
                name: "Embeddings");

            migrationBuilder.DropTable(
                name: "Publications");

            migrationBuilder.DropTable(
                name: "VideoGenerationJobs");

            migrationBuilder.DropTable(
                name: "Questions");

            migrationBuilder.DropTable(
                name: "GeneratedVideos");

            migrationBuilder.DropTable(
                name: "QuestionClusters");

            migrationBuilder.DropColumn(
                name: "AspectRatio",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "DesiredDurationSeconds",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "GenerationNotes",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "MaxSceneDurationSeconds",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "MinSceneDurationSeconds",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "OutputHeight",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "OutputWidth",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "SpeechModel",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "TargetSceneCount",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "TextModel",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "VideoModel",
                table: "Projects");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:PostgresExtension:vector", ",,");
        }
    }
}
