using System.Globalization;
using System.Text;
using Discord;
using Discord.Interactions;
using DiscordBot.Abstractions.Commands;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Results;
using DiscordBot.Modules.Twitch.Resources;
using Microsoft.Extensions.Localization;

namespace DiscordBot.Modules.Twitch;

// The descriptions here are what Discord shows for unsupported languages. They equal the English ones in Commands.resx.
[Group("twitch", "Twitch notifications of this server")]
public sealed class TwitchCommands(TwitchService streamers, IStringLocalizer<Texts> texts) : BotInteractionModule
{
    // A typed name can also be a number.
    private const string IdPrefix = "id:";

    private const int MaxNameLength = 60;

    // Reserves space for the note about further streamers.
    private const int MaxListLength = 1850;

    [SlashCommand("add", "Posts a notification when a streamer goes live")]
    public async Task AddAsync(
        [Summary("streamer", "Name or address of the Twitch channel"), MaxLength(StreamerName.MaxLength)]
        string streamer,
        [Summary("channel", "Where to post notifications, otherwise in the current channel")]
        [ChannelTypes(ChannelType.Text, ChannelType.News)]
        IGuildChannel? channel = null,
        [Summary("roles", "Roles to notify, for example: @Members @Events")]
        string? roles = null,
        [Summary("message", "Your own text instead of the standard one"), MaxLength(TwitchMessages.MaxTextLength)]
        string? message = null)
    {
        await DeferAsync(ephemeral: true);
        if (RoleMentions.Parse(roles, Context.Interaction.GuildId ?? 0) is not { } roleIds)
        {
            await ReplyWithErrorAsync(new Error(ErrorCodes.InvalidRoleMentions));
            return;
        }

        var channelId = channel?.Id ?? Context.Interaction.ChannelId ?? 0;
        var added = await streamers.AddAsync(GetActor(), channelId, streamer, roleIds, message);
        if (!added.Succeeded)
        {
            await ReplyWithErrorAsync(added.Error);
            return;
        }

        var name = GetName(added.Value);
        var target = MentionUtils.MentionChannel(channelId);
        string reply = added.Value.Roles.Count == 0
            ? texts["Added", name, target]
            : texts["Added.WithRoles", name, target, GetMentions(added.Value.Roles)];
        await ReplyPrivatelyAsync(added.Value.IsLive ? $"{reply}\n{texts["Added.IsLive"]}" : reply);
    }

    [SlashCommand("list", "Shows the streamers of this server")]
    public async Task ListAsync()
    {
        await DeferAsync(ephemeral: true);
        var found = await streamers.GetAllAsync(GetActor());
        await (found.Succeeded ? ReplyPrivatelyAsync(CreateList(found.Value)) : ReplyWithErrorAsync(found.Error));
    }

    [SlashCommand("remove", "Stops notifications about a streamer")]
    public async Task RemoveAsync(
        [Summary("streamer", "Choose one of the suggested streamers"), Autocomplete]
        string streamer)
    {
        await DeferAsync(ephemeral: true);
        // Without choosing a suggestion, Discord sends the typed text.
        var removed = streamer.StartsWith(IdPrefix, StringComparison.Ordinal)
            && long.TryParse(streamer.AsSpan(IdPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? await streamers.RemoveAsync(GetActor(), id)
            : new Error(TwitchErrors.SubscriptionNotFound);
        await (removed.Succeeded ? ReplyPrivatelyAsync(texts["Removed"]) : ReplyWithErrorAsync(removed.Error));
    }

    [AutocompleteCommand("streamer", "remove")]
    public async Task SuggestAsync()
    {
        var interaction = (IAutocompleteInteraction)Context.Interaction;
        var search = interaction.Data.Current.Value?.ToString() ?? "";
        var found = await streamers.GetAllAsync(GetActor());
        await interaction.RespondAsync((found.Value ?? [])
            .Where(streamer => streamer.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                || streamer.Login.Contains(search, StringComparison.OrdinalIgnoreCase))
            .Take(SlashCommandBuilder.MaxOptionsCount)
            .Select(streamer => new AutocompleteResult(
                ForeignText.Truncate(
                    $"{ForeignText.Truncate(streamer.Name, MaxNameLength)} ({GetChannelName(streamer)})", 100),
                string.Create(CultureInfo.InvariantCulture, $"{IdPrefix}{streamer.Id}"))));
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
            var streamer = all[index];
            var line = $"- **{GetName(streamer)}** → {(streamer.ChannelId is { } id ? MentionUtils.MentionChannel(id) : GetChannelName(streamer))}";
            if (streamer.Paused || streamer.IsLive)
            {
                line += $" ({texts[streamer.Paused ? "Status.Paused" : "Status.Live"]})";
            }

            if (streamer.Roles.Count > 0)
            {
                line += $"\n  {texts["Notifies", GetMentions(streamer.Roles)]}";
            }

            if (streamer.ChannelId is not null
                && streamer.Roles.Where(role => !role.BotCanMention).ToList() is { Count: > 0 } silent)
            {
                line += $"\n  ⚠️ {texts["Notifies.BotCannot", GetMentions(silent)]}";
            }

            if (streamer.Error is not null)
            {
                line += $"\n  ⚠️ {Errors.Localize(streamer.Error)}";
            }

            if (list.Length + line.Length > MaxListLength)
            {
                return list.Append(texts["List.More", all.Count - index]).ToString();
            }

            list.Append(line).Append('\n');
        }

        return list.ToString();
    }

    private static string GetName(SubscriptionInfo streamer) => ForeignText.Escape(streamer.Name, MaxNameLength);

    // Nobody is notified by private replies.
    private string GetMentions(IEnumerable<MentionableRole> roles) => string.Join(", ", roles.Select(
        role => role.Id == Context.Interaction.GuildId ? role.DisplayName : MentionUtils.MentionRole(role.Id)));

    private string GetChannelName(SubscriptionInfo streamer) =>
        streamer.ChannelName is { } name ? $"#{name}" : texts["Channel.Hidden"];
}
