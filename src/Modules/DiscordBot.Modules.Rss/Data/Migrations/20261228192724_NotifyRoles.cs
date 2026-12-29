using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DiscordBot.Modules.Rss.Data.Migrations
{
    /// <inheritdoc />
    public partial class NotifyRoles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long[]>(
                name: "mention_role_ids",
                schema: "rss",
                table: "subscriptions",
                type: "bigint[]",
                nullable: false,
                defaultValue: new long[0]);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "mention_role_ids",
                schema: "rss",
                table: "subscriptions");
        }
    }
}
