using System.Globalization;
using System.Reflection;
using DiscordBot.Abstractions.Localization;

namespace DiscordBot.Host.Content;

/// <summary>User documentation from the Markdown files in the <c>Docs</c> folders of the host and the modules.</summary>
public static class Documentation
{
    /// <summary>General pages in the order of the navigation. Their titles are in the website texts.</summary>
    public static IReadOnlyList<string> Topics { get; } = ["getting-started", "permissions"];

    public static string? FindTopic(string topic) =>
        Topics.Contains(topic) ? Find(typeof(Documentation).Assembly, $"{topic}/") : null;

    public static string? FindModule(Assembly module) => Find(module, "");

    /// <summary>In the current UI language, or null if the text does not exist in any language.</summary>
    private static string? Find(Assembly assembly, string folder) =>
        Read(assembly, folder, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)
        ?? SupportedLanguages.All.Select(language => Read(assembly, folder, language.Code))
            .FirstOrDefault(text => text is not null);

    public static string? Read(Assembly assembly, string folder, string language)
    {
        using var stream = assembly.GetManifestResourceStream($"Docs/{folder}{language}.md");
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
