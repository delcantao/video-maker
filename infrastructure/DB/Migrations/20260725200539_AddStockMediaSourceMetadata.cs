using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VideoMaker.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddStockMediaSourceMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SourceMetadataJson",
                table: "Assets",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SourceMetadataJson",
                table: "Assets");
        }
    }
}
