using System.Globalization;
using DiscordBot.Abstractions.Localization;
using DiscordBot.Core.Configuration;
using Microsoft.Extensions.Options;

namespace DiscordBot.Host.Content;

/// <summary>
/// Legal notice and privacy policy, which the operator provides as Markdown files. They are read again for every
/// request, so changes take effect without a restart.
/// </summary>
public sealed partial class LegalTexts(
    IWebHostEnvironment environment, IConfiguration configuration, IOptions<BotOptions> options,
    ILogger<LegalTexts> logger)
{
    public const string LegalNotice = "legal-notice";
    public const string Privacy = "privacy";

    // How the note at the top of the templates in legal/examples begins, per language.
    private static readonly string[] _templateNotes = ["> Template.", "> Vorlage."];

    // Only changed for development, where the folder is not next to the program.
    private readonly string _directory = Path.Combine(
        environment.ContentRootPath, configuration["Bot:LegalDirectory"] ?? "legal");

    public bool Exists(string document) => FindPath(document) is not null;

    /// <summary>In the current UI language, otherwise in any other one. Null if there is no text at all.</summary>
    public async Task<string?> FindAsync(string document) =>
        FindPath(document) is { } path ? await File.ReadAllTextAsync(path) : null;

    /// <summary>Whether a text still contains the note of the template, in any language.</summary>
    public async Task<bool> IsUnfinishedAsync(string document)
    {
        foreach (var path in SupportedLanguages.All.Select(language => GetPath(document, language.Code)).Where(File.Exists))
        {
            if (IsTemplate(await File.ReadAllTextAsync(path)))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsTemplate(string text) =>
        text.Split('\n').Any(line => _templateNotes.Any(note => line.StartsWith(note, StringComparison.Ordinal)));

    public void WarnIfMissing()
    {
        if (new Uri(options.Value.PublicBaseUrl).IsLoopback)
        {
            return;
        }

        foreach (var document in new[] { LegalNotice, Privacy }.Where(document => !Exists(document)))
        {
            LogMissing(document);
        }
    }

    private string? FindPath(string document) =>
        SupportedLanguages.All
            .OrderByDescending(language => language.Code == CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)
            .Select(language => GetPath(document, language.Code))
            .FirstOrDefault(File.Exists);

    private string GetPath(string document, string language) => Path.Combine(_directory, $"{document}.{language}.md");

    [LoggerMessage(LogLevel.Warning,
        "The website is public, but the folder 'legal' contains no {Document}. Templates are in legal/examples")]
    private partial void LogMissing(string document);
}
