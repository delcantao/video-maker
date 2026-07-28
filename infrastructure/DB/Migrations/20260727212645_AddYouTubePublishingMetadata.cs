using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VideoMaker.Infrastructure.DB.Migrations
{
    /// <inheritdoc />
    public partial class AddYouTubePublishingMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "YouTubeDescription",
                table: "Scripts",
                type: "character varying(600)",
                maxLength: 600,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "YouTubeHashtags",
                table: "Scripts",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "YouTubeDescription",
                table: "Scripts");

            migrationBuilder.DropColumn(
                name: "YouTubeHashtags",
                table: "Scripts");
        }
    }
}
