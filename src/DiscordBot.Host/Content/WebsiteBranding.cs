using System.Globalization;
using DiscordBot.Core.Configuration;
using DiscordBot.Core.Guilds;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Options;

namespace DiscordBot.Host.Content;

/// <param name="IsAvatar">Whether it is the picture of the bot, which Discord always shows as a circle.</param>
public sealed record WebsiteImage(string Url, bool IsAvatar);

/// <summary>
/// Name and image of the public website. Without own values of the operator, they are those of the bot in Discord.
/// The image is looked up for every request, so a new file is used without a restart.
/// </summary>
public sealed partial class WebsiteBranding(
    IWebHostEnvironment environment, IConfiguration configuration, IOptions<BotOptions> options, IBotIdentity bot,
    ILogger<WebsiteBranding> logger)
{
    public const string ImagePath = "/branding/image";

    private static readonly FileExtensionContentTypeProvider _contentTypes = new();

    // Only changed for development, where the folder is not next to the program.
    private readonly string _directory = Path.GetFullPath(Path.Combine(
        environment.ContentRootPath, configuration["Bot:BrandingDirectory"] ?? "branding"));

    public string Name => string.IsNullOrWhiteSpace(options.Value.WebsiteName)
        ? bot.Name ?? "Discord Bot"
        : options.Value.WebsiteName;

    /// <summary>Null if there is neither an own image nor a picture of the bot.</summary>
    public WebsiteImage? FindImage()
    {
        if (IsAddress)
        {
            return new WebsiteImage(options.Value.WebsiteImage!, IsAvatar: false);
        }

        if (FindFile() is { } file)
        {
            // Browsers load the image again as soon as the file has changed.
            var version = file.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
            return new WebsiteImage($"{ImagePath}?v={version}", IsAvatar: false);
        }

        return bot.AvatarUrl is { } avatar ? new WebsiteImage(avatar, IsAvatar: true) : null;
    }

    /// <summary>Only ever returns the configured file, never another one from the folder.</summary>
    public IResult GetImageFile(HttpContext context)
    {
        if (FindFile() is not { } file || !_contentTypes.TryGetContentType(file.Name, out var contentType))
        {
            return Results.NotFound();
        }

        context.Response.Headers.CacheControl = "public, max-age=86400";
        return Results.File(file.FullName, contentType, lastModified: file.LastWriteTimeUtc);
    }

    public void WarnIfMissing()
    {
        if (!string.IsNullOrWhiteSpace(options.Value.WebsiteImage) && !IsAddress && FindFile() is null)
        {
            LogMissing(options.Value.WebsiteImage);
        }
    }

    private bool IsAddress =>
        options.Value.WebsiteImage?.StartsWith("https://", StringComparison.OrdinalIgnoreCase) == true;

    private FileInfo? FindFile()
    {
        if (string.IsNullOrWhiteSpace(options.Value.WebsiteImage) || IsAddress)
        {
            return null;
        }

        var file = new FileInfo(Path.Combine(_directory, options.Value.WebsiteImage));
        return file.Exists ? file : null;
    }

    [LoggerMessage(LogLevel.Warning,
        "The folder 'branding' does not contain the image {File} from WEBSITE_IMAGE. The picture of the bot is used")]
    private partial void LogMissing(string file);
}
