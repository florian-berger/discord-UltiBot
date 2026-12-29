using System.Text.RegularExpressions;
using DiscordBot.Abstractions.Localization;
using DiscordBot.Core.Configuration;
using DiscordBot.Host.Content;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DiscordBot.UnitTests;

public sealed partial class DocumentationTests
{
    private static TextPlaceholders CreatePlaceholders(params KeyValuePair<string, string?>[] settings) => new(
        new ConfigurationBuilder().AddInMemoryCollection(settings).Build(),
        Options.Create(new BotOptions { AuditLogRetentionDays = 42, EncryptionKey = "secret" }),
        NullLogger<TextPlaceholders>.Instance);

    private static IEnumerable<(string Name, string? Text)> AllTexts() =>
        from language in SupportedLanguages.All
        from text in Documentation.Topics
            .Select(topic => (
                $"{topic} ({language.Code})",
                Documentation.Read(typeof(Documentation).Assembly, $"{topic}/", language.Code)))
            .Concat(ProjectAssemblies.Modules.Select(module => (
                $"{module.GetName().Name} ({language.Code})", Documentation.Read(module, "", language.Code))))
        select text;

    [Fact]
    public void Every_topic_and_module_is_documented_in_every_language() =>
        Assert.All(AllTexts(), text => Assert.False(string.IsNullOrWhiteSpace(text.Text), text.Name));

    [Fact]
    public void All_placeholders_in_the_documentation_and_the_legal_templates_exist()
    {
        var placeholders = CreatePlaceholders();
        var templates = Directory.GetFiles(FindRepositoryFolder("legal/examples"), "*.md")
            .Select(file => (Name: file, Text: (string?)File.ReadAllText(file)))
            .ToList();
        Assert.Equal(2 * SupportedLanguages.All.Count, templates.Count);
        Assert.All(templates, text => Assert.True(LegalTexts.IsTemplate(text.Text!), text.Name));

        Assert.All(AllTexts().Concat(templates), text =>
            Assert.False(Placeholder().IsMatch(placeholders.Replace(text.Text!)), text.Name));
    }

    [Fact]
    public void Placeholders_show_the_current_settings_and_never_secrets()
    {
        var placeholders = CreatePlaceholders(KeyValuePair.Create("Raffles:RetentionDays", (string?)"7"));

        Assert.Equal("42, 7, 365", placeholders.Replace(
            "{{audit_log_retention_days}}, {{raffles_retention_days}}, {{ announcements_retention_days }}"));
        Assert.Equal("{{encryption_key}}", placeholders.Replace("{{encryption_key}}"));
    }

    [Fact]
    public void Html_in_texts_is_not_rendered()
    {
        var html = new MarkdownRenderer(CreatePlaceholders()).Render("**ok** <script>alert(1)</script>").Value;

        Assert.Contains("<strong>ok</strong>", html);
        Assert.DoesNotContain("<script", html);
    }

    private static string FindRepositoryFolder(string path)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "DiscordBot.slnx")))
        {
            folder = folder.Parent;
        }

        return Path.Combine(folder.FullName, path);
    }

    [GeneratedRegex(@"\{\{.*?\}\}")]
    private static partial Regex Placeholder();
}
