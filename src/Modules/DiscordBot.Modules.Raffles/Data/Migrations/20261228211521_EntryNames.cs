using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DiscordBot.Modules.Raffles.Data.Migrations
{
    /// <inheritdoc />
    public partial class EntryNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "display_name",
                schema: "raffles",
                table: "entries",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "display_name",
                schema: "raffles",
                table: "entries");
        }
    }
}
