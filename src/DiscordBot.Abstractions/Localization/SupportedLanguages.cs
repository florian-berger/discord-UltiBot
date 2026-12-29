using System.Globalization;

namespace DiscordBot.Abstractions.Localization;

/// <param name="Code">Language code used for the website, settings and translation files.</param>
/// <param name="NativeName">Name shown in the language menu.</param>
/// <param name="DiscordLocales">Discord client locales that map to this language.</param>
public sealed record SupportedLanguage(string Code, string NativeName, IReadOnlyList<string> DiscordLocales)
{
    public CultureInfo Culture { get; } = CultureInfo.GetCultureInfo(Code);
}

/// <summary>The single list of languages used by the website and the bot. The first entry is the fallback.</summary>
public static class SupportedLanguages
{
    public static IReadOnlyList<SupportedLanguage> All { get; } =
    [
        new("en", "English", ["en-US", "en-GB"]),
        new("de", "Deutsch", ["de"]),
    ];

    public static SupportedLanguage Fallback => All[0];

    public static SupportedLanguage? Find(string? code) => All.FirstOrDefault(language => language.Code == code);

    public static SupportedLanguage? FindByDiscordLocale(string? locale) =>
        All.FirstOrDefault(language => language.DiscordLocales.Contains(locale));
}
