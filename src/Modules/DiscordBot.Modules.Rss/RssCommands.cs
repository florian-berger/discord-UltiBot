using System.Globalization;
using System.Text;
using Discord;
using Discord.Interactions;
using DiscordBot.Abstractions.Commands;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Results;
using DiscordBot.Modules.Rss.Fetching;
using DiscordBot.Modules.Rss.Resources;
using Microsoft.Extensions.Localization;

namespace DiscordBot.Modules.Rss;

// The descriptions here are what Discord shows for unsupported languages. They equal the English ones in Commands.resx.
[Group("rss", "RSS feeds of this server")]
public sealed class RssCommands(FeedService feeds, IStringLocalizer<Texts> texts) : BotInteractionModule
{
    private const int MaxNameLength = 60;

    // Reserves space for the note about further feeds.
    private const int MaxListLength = 1850;

    [SlashCommand("add", "Posts new entries of a feed in a channel")]
    public async Task AddAsync(
        [Summary("url", "Address of the RSS or Atom feed"), MaxLength(FeedUrl.MaxLength)]
        string url,
        [Summary("channel", "Where to post new entries, otherwise in the current channel")]
        [ChannelTypes(ChannelType.Text, ChannelType.News)]
        IGuildChannel? channel = null,
        [Summary("roles", "Roles to notify, for example: @Members @Events")]
        string? roles = null)
    {
        await DeferAsync(ephemeral: true);
        if (RoleMentions.Parse(roles, Context.Interaction.GuildId ?? 0) is not { } roleIds)
        {
            await ReplyWithErrorAsync(new Error(ErrorCodes.InvalidRoleMentions));
            return;
        }

        var channelId = channel?.Id ?? Context.Interaction.ChannelId ?? 0;
        var added = await feeds.AddAsync(GetActor(), channelId, url, roleIds);
        if (!added.Succeeded)
        {
            await ReplyWithErrorAsync(added.Error);
            return;
        }

        var name = GetName(added.Value);
        var target = MentionUtils.MentionChannel(channelId);
        await ReplyPrivatelyAsync(added.Value.Roles.Count == 0
            ? texts["Added", name, target]
            : texts["Added.WithRoles", name, target, GetMentions(added.Value.Roles)]);
    }

    [SlashCommand("list", "Shows the feeds of this server")]
    public async Task ListAsync()
    {
        await DeferAsync(ephemeral: true);
        var found = await feeds.GetAllAsync(GetActor());
        await (found.Succeeded ? ReplyPrivatelyAsync(CreateList(found.Value)) : ReplyWithErrorAsync(found.Error));
    }

    [SlashCommand("remove", "Stops posting a feed")]
    public async Task RemoveAsync(
        [Summary("feed", "Choose one of the suggested feeds"), Autocomplete]
        string feed)
    {
        await DeferAsync(ephemeral: true);
        // Without choosing a suggestion, Discord sends the typed text.
        var removed = long.TryParse(feed, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? await feeds.RemoveAsync(GetActor(), id)
            : new Error(RssErrors.FeedNotFound);
        await (removed.Succeeded ? ReplyPrivatelyAsync(texts["Removed"]) : ReplyWithErrorAsync(removed.Error));
    }

    [AutocompleteCommand("feed", "remove")]
    public async Task SuggestAsync()
    {
        var interaction = (IAutocompleteInteraction)Context.Interaction;
        var search = interaction.Data.Current.Value?.ToString() ?? "";
        var found = await feeds.GetAllAsync(GetActor());
        await interaction.RespondAsync((found.Value ?? [])
            .Where(feed => feed.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                || feed.Url.Contains(search, StringComparison.OrdinalIgnoreCase))
            .Take(SlashCommandBuilder.MaxOptionsCount)
            .Select(feed => new AutocompleteResult(
                ForeignText.Truncate($"{ForeignText.Truncate(feed.Name, MaxNameLength)} ({GetChannelName(feed)})", 100),
                feed.Id.ToString(CultureInfo.InvariantCulture))));
    }

    private string CreateList(IReadOnlyList<SubscriptionInfo> all)
    {
        if (all.Count == 0)
        {
            return texts["Empty"];
        }

        var list = new StringBuilder();
        for (var index = 0; index < all.Count; index++)
        {
            var feed = all[index];
            var line = $"- **{GetName(feed)}** → {(feed.ChannelId is { } id ? MentionUtils.MentionChannel(id) : GetChannelName(feed))}";
            if (feed.Paused)
            {
                line += $" ({texts["Status.Paused"]})";
            }

            if (feed.Roles.Count > 0)
            {
                line += $"\n  {texts["Notifies", GetMentions(feed.Roles)]}";
            }

            if (feed.ChannelId is not null && feed.Roles.Where(role => !role.BotCanMention).ToList() is { Count: > 0 } silent)
            {
                line += $"\n  ⚠️ {texts["Notifies.BotCannot", GetMentions(silent)]}";
            }

            if (feed.Error is not null)
            {
                line += $"\n  ⚠️ {Errors.Localize(feed.Error)}";
            }

            if (list.Length + line.Length > MaxListLength)
            {
                return list.Append(texts["List.More", all.Count - index]).ToString();
            }

            list.Append(line).Append('\n');
        }

        return list.ToString();
    }

    private static string GetName(SubscriptionInfo feed) => ForeignText.Escape(feed.Name, MaxNameLength);

    // Nobody is notified by private replies.
    private string GetMentions(IEnumerable<MentionableRole> roles) => string.Join(", ", roles.Select(
        role => role.Id == Context.Interaction.GuildId ? role.DisplayName : MentionUtils.MentionRole(role.Id)));

    private string GetChannelName(SubscriptionInfo feed) =>
        feed.ChannelName is { } name ? $"#{name}" : texts["Channel.Hidden"];
}
