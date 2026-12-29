using System.Globalization;
using Discord;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Modules.Twitch.Api;
using DiscordBot.Modules.Twitch.Data;
using DiscordBot.Modules.Twitch.Resources;
using Microsoft.Extensions.Localization;

namespace DiscordBot.Modules.Twitch;

/// <summary>The public messages, in the language of the server.</summary>
public sealed class TwitchMessages(IGuildSettings settings, IStringLocalizer<Texts> texts, TimeProvider time)
{
    public const int MaxTextLength = 1000;

    private const int MaxTitleLength = 256;
    private const int MaxNameLength = 100;

    private static readonly Color _color = new(0x9146FF);

    /// <param name="stream">Null for a test while the streamer is offline.</param>
    /// <param name="roleIds">Roles to mention and to notify.</param>
    /// <param name="simple">Without images, in case Discord does not accept one of them.</param>
    public async Task<OutgoingMessage> CreateAsync(
        Streamer streamer, LiveStream? stream, Subscription subscription, IReadOnlyCollection<ulong> roleIds,
        bool simple = false, CancellationToken cancellationToken = default)
    {
        // Ends with this method, because .NET restores the language when an async method returns.
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture =
            (await settings.GetAsync(subscription.GuildId, cancellationToken)).Language.Culture;
        var now = time.GetUtcNow();
        var url = StreamerName.GetUrl(streamer.Login);
        var name = ForeignText.Truncate(streamer.DisplayName, MaxNameLength);
        var title = stream is null ? texts["Post.Test"].Value : stream.Title;
        var embed = new EmbedBuilder()
            .WithColor(_color)
            .WithAuthor(
                name,
                simple || streamer.ProfileImageUrl is null ? null : ImageUrls.WithTimestamp(streamer.ProfileImageUrl, now),
                url)
            .WithTitle(ForeignText.Escape(title.Length == 0 ? name : title, MaxTitleLength))
            .WithUrl(url);
        if (stream is { Category.Length: > 0 })
        {
            embed.AddField(texts["Post.Category"], ForeignText.Escape(stream.Category, MaxTitleLength), inline: true);
        }

        embed.AddField(
            texts["Post.Started"],
            TimestampTag.FormatFromDateTimeOffset(stream?.StartedAt ?? now, TimestampTagStyles.Relative), inline: true);
        if (!simple && stream?.PreviewUrl is { } preview)
        {
            embed.WithImageUrl(ImageUrls.WithTimestamp(preview, now));
        }

        // The text is what appears in notifications on phones.
        return new OutgoingMessage(
                embed.Build(),
                subscription.Message ?? texts["Post.Live", ForeignText.Escape(name, MaxNameLength)],
                new ComponentBuilder().WithButton(texts["Post.Watch"], style: ButtonStyle.Link, url: url).Build())
            .WithRoleMentions(subscription.GuildId, roleIds);
    }
}
