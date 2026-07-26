using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VideoMaker.Infrastructure.DB.Migrations
{
    /// <inheritdoc />
    public partial class AddInstagramThumbnailAndYouTubePublishing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "InstagramThumbnailBackgroundPath",
                table: "Projects",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InstagramThumbnailModel",
                table: "Projects",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InstagramThumbnailPath",
                table: "Projects",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InstagramThumbnailProvider",
                table: "Projects",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InstagramThumbnailQuestion",
                table: "Projects",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "YouTubeThumbnailUploaded",
                table: "Projects",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "YouTubeUploadWarning",
                table: "Projects",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "YouTubeUploadedAt",
                table: "Projects",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "YouTubeUrl",
                table: "Projects",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "YouTubeVideoId",
                table: "Projects",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "YouTubeCredentials",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProtectedAccessToken = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    ProtectedRefreshToken = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    AccessTokenExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Scope = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    TokenType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_YouTubeCredentials", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_YouTubeCredentials_UpdatedAt",
                table: "YouTubeCredentials",
                column: "UpdatedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "YouTubeCredentials");

            migrationBuilder.DropColumn(
                name: "InstagramThumbnailBackgroundPath",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "InstagramThumbnailModel",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "InstagramThumbnailPath",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "InstagramThumbnailProvider",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "InstagramThumbnailQuestion",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "YouTubeThumbnailUploaded",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "YouTubeUploadWarning",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "YouTubeUploadedAt",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "YouTubeUrl",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "YouTubeVideoId",
                table: "Projects");
        }
    }
}
