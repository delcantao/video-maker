using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VideoMaker.Infrastructure.DB.Migrations
{
    /// <inheritdoc />
    public partial class AddManualContentIdeas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Approach",
                table: "Questions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Category",
                table: "Questions",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CharacterId",
                table: "Questions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Complexity",
                table: "Questions",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CreatedBy",
                table: "Questions",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "GenerateImmediately",
                table: "Questions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "HasDifferentApproach",
                table: "Questions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Hook",
                table: "Questions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "IdempotencyKey",
                table: "Questions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "KeywordsJson",
                table: "Questions",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MainPointsJson",
                table: "Questions",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "NormalizationEstimatedCost",
                table: "Questions",
                type: "numeric(20,8)",
                precision: 20,
                scale: 8,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<long>(
                name: "NormalizationInputTokens",
                table: "Questions",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NormalizationModel",
                table: "Questions",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "NormalizationOutputTokens",
                table: "Questions",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "NormalizationProcessingMilliseconds",
                table: "Questions",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NormalizationProvider",
                table: "Questions",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Priority",
                table: "Questions",
                type: "character varying(24)",
                maxLength: 24,
                nullable: false,
                defaultValue: "Normal");

            migrationBuilder.AddColumn<string>(
                name: "ProcessingError",
                table: "Questions",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProvisionalTitle",
                table: "Questions",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RawInput",
                table: "Questions",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SearchTermsJson",
                table: "Questions",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "Questions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "YouTubeComment");

            migrationBuilder.AddColumn<string>(
                name: "Subject",
                table: "Questions",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SuggestedDurationSeconds",
                table: "Questions",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Questions_CharacterId",
                table: "Questions",
                column: "CharacterId");

            migrationBuilder.CreateIndex(
                name: "IX_Questions_IdempotencyKey",
                table: "Questions",
                column: "IdempotencyKey",
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Questions_Source_CreatedAt",
                table: "Questions",
                columns: new[] { "Source", "CreatedAt" });

            migrationBuilder.AddForeignKey(
                name: "FK_Questions_Characters_CharacterId",
                table: "Questions",
                column: "CharacterId",
                principalTable: "Characters",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Questions_Characters_CharacterId",
                table: "Questions");

            migrationBuilder.DropIndex(
                name: "IX_Questions_CharacterId",
                table: "Questions");

            migrationBuilder.DropIndex(
                name: "IX_Questions_IdempotencyKey",
                table: "Questions");

            migrationBuilder.DropIndex(
                name: "IX_Questions_Source_CreatedAt",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "Approach",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "Category",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "CharacterId",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "Complexity",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "GenerateImmediately",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "HasDifferentApproach",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "Hook",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "KeywordsJson",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "MainPointsJson",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "NormalizationEstimatedCost",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "NormalizationInputTokens",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "NormalizationModel",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "NormalizationOutputTokens",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "NormalizationProcessingMilliseconds",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "NormalizationProvider",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "Priority",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "ProcessingError",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "ProvisionalTitle",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "RawInput",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "SearchTermsJson",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "Subject",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "SuggestedDurationSeconds",
                table: "Questions");
        }
    }
}
