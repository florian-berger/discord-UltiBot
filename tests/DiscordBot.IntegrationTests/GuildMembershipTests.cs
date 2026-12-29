using DiscordBot.Core.Data;
using DiscordBot.Core.Guilds;
using Microsoft.EntityFrameworkCore;

namespace DiscordBot.IntegrationTests;

public sealed class GuildMembershipTests(PostgreSqlFixture database)
{
    private static CurrentGuild Current(ulong id) => new(id, $"Guild {id}", null);

    private static async Task<IReadOnlyList<ulong>> ReconcileAsync(TestBot bot, params ulong[] ids) =>
        (await bot.Get<GuildMembershipService>().ReconcileAsync([.. ids.Select(Current)])).Leave;

    private static Task<Guild?> FindAsync(TestBot bot, ulong id) =>
        bot.QueryAsync(context => context.Guilds.SingleOrDefaultAsync(guild => guild.GuildId == id));

    [Fact]
    public async Task First_start_adopts_all_guilds_even_if_new_ones_are_not_allowed()
    {
        await using var bot = await TestBot.StartAsync(database, allowNewGuilds: false);

        Assert.Empty(await ReconcileAsync(bot, 1, 2));
        Assert.Equal("de", (await FindAsync(bot, 1))!.Language);
    }

    [Fact]
    public async Task Later_starts_reject_guilds_joined_while_offline()
    {
        await using var bot = await TestBot.StartAsync(database, allowNewGuilds: false);
        await ReconcileAsync(bot, 1);

        Assert.Equal([2UL], await ReconcileAsync(bot, 1, 2));
        Assert.Null(await FindAsync(bot, 2));
    }

    [Fact]
    public async Task An_empty_guild_list_after_the_first_start_does_not_allow_new_guilds()
    {
        await using var bot = await TestBot.StartAsync(database, allowNewGuilds: false);
        await ReconcileAsync(bot);

        Assert.Equal([1UL], await ReconcileAsync(bot, 1));
    }

    [Fact]
    public async Task Joining_is_only_accepted_if_allowed()
    {
        await using var open = await TestBot.StartAsync(database, allowNewGuilds: true);
        await using var closed = await TestBot.StartAsync(database, allowNewGuilds: false);

        Assert.True(await open.JoinAsync());
        Assert.False(await closed.JoinAsync());
    }

    [Fact]
    public async Task Adding_a_removed_bot_again_counts_as_new()
    {
        await using var bot = await TestBot.StartAsync(database, allowNewGuilds: false);
        await ReconcileAsync(bot, 1);
        await bot.Get<GuildMembershipService>().HandleLeftAsync(1);

        Assert.False(await bot.JoinAsync(1));
    }

    [Fact]
    public async Task Leaving_starts_the_retention_period_and_returning_ends_it()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        await bot.Get<GuildMembershipService>().HandleLeftAsync(TestBot.GuildId);
        Assert.Equal(bot.Time.Now.AddDays(30), (await FindAsync(bot, TestBot.GuildId))!.PurgeAt);

        await bot.JoinAsync();

        var guild = (await FindAsync(bot, TestBot.GuildId))!;
        Assert.Null(guild.LeftAt);
        Assert.Null(guild.PurgeAt);
    }

    [Fact]
    public async Task Being_removed_while_offline_is_noticed_but_an_outage_is_not_a_removal()
    {
        await using var bot = await TestBot.StartAsync(database);
        await ReconcileAsync(bot, 1, 2);

        // Guild 1 is unavailable: it is reported without a name. Guild 2 is missing.
        await bot.Get<GuildMembershipService>().ReconcileAsync([new CurrentGuild(1, null, null)]);

        var unavailable = (await FindAsync(bot, 1))!;
        Assert.Null(unavailable.LeftAt);
        Assert.Equal("Guild 1", unavailable.Name);
        Assert.NotNull((await FindAsync(bot, 2))!.LeftAt);
    }

    [Fact]
    public async Task Discord_ids_with_the_highest_bit_ranges_survive_the_database()
    {
        await using var bot = await TestBot.StartAsync(database);
        const ulong large = long.MaxValue - 1;
        await bot.JoinAsync(large);

        Assert.NotNull(await FindAsync(bot, large));
    }
}
