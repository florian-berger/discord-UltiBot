using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace DiscordBot.Modules.Twitch.Data.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "twitch");

            migrationBuilder.CreateTable(
                name: "streamers",
                schema: "twitch",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    twitch_user_id = table.Column<string>(type: "text", nullable: false),
                    login = table.Column<string>(type: "text", nullable: false),
                    display_name = table.Column<string>(type: "text", nullable: false),
                    profile_image_url = table.Column<string>(type: "text", nullable: true),
                    is_live = table.Column<bool>(type: "boolean", nullable: false),
                    last_live_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_stream_id = table.Column<string>(type: "text", nullable: true),
                    last_stream_started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    session_id = table.Column<string>(type: "text", nullable: true),
                    session_started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_streamers", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "subscriptions",
                schema: "twitch",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    streamer_id = table.Column<long>(type: "bigint", nullable: false),
                    guild_id = table.Column<long>(type: "bigint", nullable: false),
                    channel_id = table.Column<long>(type: "bigint", nullable: false),
                    mention_role_ids = table.Column<long[]>(type: "bigint[]", nullable: false),
                    message = table.Column<string>(type: "text", nullable: true),
                    active_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_session_id = table.Column<string>(type: "text", nullable: true),
                    paused = table.Column<bool>(type: "boolean", nullable: false),
                    last_error = table.Column<string>(type: "text", nullable: true),
                    retry_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_subscriptions", x => x.id);
                    table.ForeignKey(
                        name: "fk_subscriptions_streamers_streamer_id",
                        column: x => x.streamer_id,
                        principalSchema: "twitch",
                        principalTable: "streamers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_streamers_twitch_user_id",
                schema: "twitch",
                table: "streamers",
                column: "twitch_user_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_subscriptions_guild_id",
                schema: "twitch",
                table: "subscriptions",
                column: "guild_id");

            migrationBuilder.CreateIndex(
                name: "ix_subscriptions_streamer_id_channel_id",
                schema: "twitch",
                table: "subscriptions",
                columns: new[] { "streamer_id", "channel_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "subscriptions",
                schema: "twitch");

            migrationBuilder.DropTable(
                name: "streamers",
                schema: "twitch");
        }
    }
}
