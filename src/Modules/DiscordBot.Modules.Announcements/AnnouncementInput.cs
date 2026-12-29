using System.Globalization;
using Discord;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Results;

namespace DiscordBot.Modules.Announcements;

/// <summary>Codes of this module. Their texts are in Resources/Texts.resx, with the prefix "Error.".</summary>
public static class AnnouncementErrors
{
    public const string TitleMissing = "announcements.title_missing";
    public const string TitleTooLong = "announcements.title_too_long";
    public const string DescriptionMissing = "announcements.description_missing";
    public const string DescriptionTooLong = "announcements.description_too_long";
    public const string InvalidLink = "announcements.invalid_link";
    public const string InvalidThumbnail = "announcements.invalid_thumbnail";
    public const string InvalidColor = "announcements.invalid_color";

    /// <summary>The roles chosen in the command are no longer in memory.</summary>
    public const string RolesForgotten = "announcements.roles_forgotten";
}

/// <summary>What a user has entered, on the website or in Discord. Not checked yet.</summary>
public sealed record AnnouncementInput(
    string? Title = null, string? Description = null, string? Link = null, string? ThumbnailUrl = null,
    string? Color = null)
{
    /// <summary>Roles to notify.</summary>
    public IReadOnlyList<ulong> RoleIds { get; init; } = [];

    public const int MaxTitleLength = 256;

    /// <summary>The most a form in Discord accepts. An embed could be slightly longer.</summary>
    public const int MaxDescriptionLength = 4000;

    public const int MaxLinkLength = 2000;

    public Result<AnnouncementContent> Validate()
    {
        var title = Title?.Trim() ?? "";
        // Browsers send Windows line breaks.
        var description = Description?.ReplaceLineEndings("\n").Trim() ?? "";
        var link = NullIfEmpty(Link);
        var thumbnail = NullIfEmpty(ThumbnailUrl);
        var color = NullIfEmpty(Color);
        uint? rgb = null;

        if (title.Length == 0)
        {
            return new Error(AnnouncementErrors.TitleMissing);
        }

        if (title.Length > MaxTitleLength)
        {
            return new Error(AnnouncementErrors.TitleTooLong, MaxTitleLength);
        }

        if (description.Length == 0)
        {
            return new Error(AnnouncementErrors.DescriptionMissing);
        }

        if (description.Length > MaxDescriptionLength)
        {
            return new Error(AnnouncementErrors.DescriptionTooLong, MaxDescriptionLength);
        }

        if (link is not null && !IsValidLink(link))
        {
            return new Error(AnnouncementErrors.InvalidLink);
        }

        if (thumbnail is not null && !ImageUrls.IsValid(thumbnail))
        {
            return new Error(AnnouncementErrors.InvalidThumbnail);
        }

        if (color is not null && (rgb = ParseColor(color)) is null)
        {
            return new Error(AnnouncementErrors.InvalidColor);
        }

        return new AnnouncementContent(title, description, link, thumbnail, rgb);
    }

    public static bool IsValidLink(string link) =>
        link.Length <= MaxLinkLength && Uri.TryCreate(link, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    /// <summary>Accepts "#RRGGBB", also without "#".</summary>
    public static uint? ParseColor(string text)
    {
        var digits = text.StartsWith('#') ? text[1..] : text;
        return digits.Length == 6
            && uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb)
                ? rgb
                : null;
    }

    private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

/// <summary>A checked announcement.</summary>
/// <param name="Color">RGB value.</param>
public sealed record AnnouncementContent(
    string Title, string Description, string? Link, string? ThumbnailUrl, uint? Color)
{
    /// <summary>The same for the website and the command. Author and time never come from the form.</summary>
    public Embed ToEmbed(Actor author, DateTimeOffset sentAt)
    {
        var embed = new EmbedBuilder()
            .WithAuthor(author.DisplayName, author.AvatarUrl)
            .WithTitle(Title)
            .WithDescription(Description)
            .WithTimestamp(sentAt);
        if (Link is not null)
        {
            embed.WithUrl(Link);
        }

        if (ThumbnailUrl is not null)
        {
            embed.WithThumbnailUrl(ImageUrls.WithTimestamp(ThumbnailUrl, sentAt));
        }

        if (Color is { } color)
        {
            embed.WithColor(new Color(color));
        }

        return embed.Build();
    }
}
