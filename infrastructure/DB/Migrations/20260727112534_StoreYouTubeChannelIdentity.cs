using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VideoMaker.Infrastructure.DB.Migrations
{
    /// <inheritdoc />
    public partial class StoreYouTubeChannelIdentity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ChannelId",
                table: "YouTubeCredentials",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ChannelThumbnailUrl",
                table: "YouTubeCredentials",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ChannelTitle",
                table: "YouTubeCredentials",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ChannelId",
                table: "YouTubeCredentials");

            migrationBuilder.DropColumn(
                name: "ChannelThumbnailUrl",
                table: "YouTubeCredentials");

            migrationBuilder.DropColumn(
                name: "ChannelTitle",
                table: "YouTubeCredentials");
        }
    }
}
