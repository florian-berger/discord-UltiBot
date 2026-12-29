using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Text.RegularExpressions;
using DiscordBot.Abstractions.Localization;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Resources;
using DiscordBot.Abstractions.Results;

namespace DiscordBot.UnitTests;

public sealed partial class TranslationTests
{
    [Fact]
    public void Every_text_exists_in_every_language_with_the_same_placeholders()
    {
        var problems = new List<string>();
        var checkedTexts = 0;
        foreach (var (assembly, name) in FindResources())
        {
            var fallback = Read(assembly, name, CultureInfo.InvariantCulture)!;
            checkedTexts += fallback.Count;
            foreach (var language in SupportedLanguages.All.Skip(1))
            {
                var translated = Read(assembly, name, language.Culture) ?? [];
                problems.AddRange(fallback.Keys.Except(translated.Keys).Select(key => $"{name}: {key} is missing in {language.Code}"));
                problems.AddRange(translated.Keys.Except(fallback.Keys).Select(key => $"{name}: {key} only exists in {language.Code}"));
                problems.AddRange(fallback.Keys.Intersect(translated.Keys)
                    .Where(key => string.IsNullOrWhiteSpace(translated[key]) || !Placeholders(fallback[key]).SetEquals(Placeholders(translated[key])))
                    .Select(key => $"{name}: {key} is empty or has other placeholders in {language.Code}"));
            }
        }

        Assert.NotEqual(0, checkedTexts);
        Assert.Empty(problems);
    }

    [Fact]
    public void Every_shared_error_code_has_a_text()
    {
        var codes = typeof(ErrorCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(field => (string)field.GetRawConstantValue()!);
        var texts = Read(typeof(ErrorTexts).Assembly, typeof(ErrorTexts).FullName!, CultureInfo.InvariantCulture)!;

        Assert.Equal(codes.Order(), texts.Keys.Order());
    }

    [Fact]
    public void Every_module_has_a_name_and_a_description() =>
        Assert.All(ProjectAssemblies.CreateModules(), module =>
        {
            var type = module.Descriptor.Texts;
            var texts = Read(type.Assembly, type.FullName!, CultureInfo.InvariantCulture)!;
            Assert.Contains(ModuleDescriptor.NameKey, texts.Keys);
            Assert.Contains(ModuleDescriptor.DescriptionKey, texts.Keys);
        });

    private static IEnumerable<(Assembly Assembly, string Name)> FindResources() =>
        from assembly in ProjectAssemblies.All
        from resource in assembly.GetManifestResourceNames()
        where resource.EndsWith(".resources", StringComparison.Ordinal)
        select (assembly, resource[..^".resources".Length]);

    private static Dictionary<string, string>? Read(Assembly assembly, string name, CultureInfo culture) =>
        new ResourceManager(name, assembly).GetResourceSet(culture, createIfNotExists: true, tryParents: false)
            ?.Cast<DictionaryEntry>()
            .ToDictionary(entry => (string)entry.Key, entry => (string)entry.Value!);

    private static HashSet<string> Placeholders(string text) =>
        [.. PlaceholderPattern().Matches(text).Select(match => match.Value)];

    [GeneratedRegex(@"\{\d+[^}]*\}")]
    private static partial Regex PlaceholderPattern();
}
