using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VideoMaker.Infrastructure.DB.Migrations
{
    /// <inheritdoc />
    public partial class AddEditorialQuestionQueue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TargetKind",
                table: "Questions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "GeneratedVideos",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "GeneratedVideos",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE "Questions"
                SET "TargetKind" = 'YouTubeShort'
                WHERE "TargetKind" IS NULL;

                UPDATE "GeneratedVideos"
                SET "Kind" = 'YouTubeShort'
                WHERE "Kind" IS NULL;

                UPDATE "GeneratedVideos" AS generated
                SET "Source" = COALESCE(
                    (
                        SELECT CASE
                            WHEN question."Source" = 'Manual'
                                THEN 'Manual'
                            ELSE 'YouTubeComment'
                        END
                        FROM "Questions" AS question
                        WHERE question."ClusterId" =
                              generated."QuestionClusterId"
                        ORDER BY CASE
                            WHEN question."Source" = 'Manual' THEN 0
                            ELSE 1
                        END
                        LIMIT 1
                    ),
                    'YouTubeComment')
                WHERE generated."Source" IS NULL;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "TargetKind",
                table: "Questions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(32)",
                oldMaxLength: 32,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Kind",
                table: "GeneratedVideos",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(32)",
                oldMaxLength: 32,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Source",
                table: "GeneratedVideos",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(32)",
                oldMaxLength: 32,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Questions_Source_Status_CreatedAt",
                table: "Questions",
                columns: new[] { "Source", "Status", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Questions_Source_Status_CreatedAt",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "TargetKind",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "GeneratedVideos");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "GeneratedVideos");
        }
    }
}
