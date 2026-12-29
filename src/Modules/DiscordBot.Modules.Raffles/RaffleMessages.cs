using System.Globalization;
using Discord;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Modules.Raffles.Data;
using DiscordBot.Modules.Raffles.Resources;
using Microsoft.Extensions.Localization;

namespace DiscordBot.Modules.Raffles;

/// <summary>The public messages, in the language of the server.</summary>
public sealed class RaffleMessages(IGuildSettings settings, IStringLocalizer<Texts> texts)
{
    public const string EnterId = "raffles:enter:";

    private const int MaxFieldLength = 1024;

    /// <summary>The raffle itself, with a button that only works while it is running.</summary>
    /// <param name="winners">Without those who were replaced.</param>
    public async Task<OutgoingMessage> CreateRaffleAsync(
        Raffle raffle, int entries, IReadOnlyCollection<ulong> winners, CancellationToken cancellationToken = default)
    {
        // Ends with this method, because .NET restores the language when an async method returns.
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture =
            (await settings.GetAsync(raffle.GuildId, cancellationToken)).Language.Culture;
        var isOpen = raffle.Status is RaffleStatus.Pending or RaffleStatus.Active;
        var embed = new EmbedBuilder()
            .WithTitle(raffle.Name)
            .WithDescription(raffle.Description)
            .WithColor(isOpen ? new Color(0x57F287) : new Color(0x99AAB5))
            .AddField(texts["Post.Winners"], raffle.WinnerCount.ToString("N0"), inline: true)
            .AddField(texts["Post.Entries"], entries.ToString("N0"), inline: true)
            // Discord shows these in the time zone and language of each reader.
            .AddField(
                texts[isOpen ? "Post.Ends" : "Post.Ended"],
                $"{Format(raffle.EndsAt, TimestampTagStyles.Relative)} ({Format(raffle.EndsAt, TimestampTagStyles.ShortDateTime)})",
                inline: false);
        if (raffle.ImageUrl is not null)
        {
            embed.WithImageUrl(ImageUrls.WithTimestamp(raffle.ImageUrl, raffle.CreatedAt));
        }

        if (raffle.Status == RaffleStatus.Cancelled)
        {
            embed.AddField(texts["Post.Cancelled"], texts["Post.Cancelled.Text"]);
        }
        else if (!isOpen)
        {
            embed.AddField(
                texts["Post.Drawn"], winners.Count == 0 ? texts["Post.NoWinners"] : Mention(winners, MaxFieldLength));
        }

        var button = new ButtonBuilder(
            texts[isOpen ? "Post.Enter" : raffle.Status == RaffleStatus.Cancelled ? "Post.Cancelled" : "Post.Closed"],
            $"{EnterId}{raffle.Id.ToString(CultureInfo.InvariantCulture)}",
            isOpen ? ButtonStyle.Primary : ButtonStyle.Secondary,
            emote: isOpen ? new Emoji("🎉") : null,
            isDisabled: !isOpen);
        return new OutgoingMessage(embed.Build(), Components: new ComponentBuilder().WithButton(button).Build());
    }

    /// <summary>Announces and notifies the winners.</summary>
    public async Task<OutgoingMessage> CreateResultAsync(
        Raffle raffle, IReadOnlyCollection<ulong> winners, bool isReroll, CancellationToken cancellationToken = default)
    {
        // Ends with this method, because .NET restores the language when an async method returns.
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture =
            (await settings.GetAsync(raffle.GuildId, cancellationToken)).Language.Culture;
        var name = Discord.Format.Bold(Discord.Format.Sanitize(raffle.Name));
        // At most 50 mentions and an escaped name, so always below Discord's limit of 2000 characters.
        string text = winners.Count == 0
            ? texts["Result.NoWinners", name]
            : texts[
                isReroll ? "Result.Reroll" : winners.Count == 1 ? "Result.One" : "Result.Many",
                name, Mention(winners, int.MaxValue)];
        return new OutgoingMessage(Text: text, Mentions: new AllowedMentions { UserIds = [.. winners] });
    }

    private static string Mention(IReadOnlyCollection<ulong> users, int maxLength)
    {
        var text = "";
        var count = 0;
        foreach (var mention in users.Select(MentionUtils.MentionUser))
        {
            // Leaves space for the number of the others.
            if (text.Length + mention.Length > maxLength - 10)
            {
                return $"{text} +{users.Count - count}";
            }

            text += count++ == 0 ? mention : $", {mention}";
        }

        return text;
    }

    private static string Format(DateTimeOffset time, TimestampTagStyles style) =>
        TimestampTag.FormatFromDateTimeOffset(time, style);
}
