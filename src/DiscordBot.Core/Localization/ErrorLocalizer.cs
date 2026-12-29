using System.Globalization;
using DiscordBot.Abstractions.Localization;
using DiscordBot.Abstractions.Resources;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core.Modules;
using Microsoft.Extensions.Localization;

namespace DiscordBot.Core.Localization;

/// <summary>Looks for the text in the shared errors first, then in the texts of all modules.</summary>
public sealed class ErrorLocalizer(IStringLocalizerFactory factory, ModuleRegistry modules) : IErrorLocalizer
{
    public const string ModuleKeyPrefix = "Error.";

    public string Localize(Error error)
    {
        var shared = factory.Create(typeof(ErrorTexts));
        var text = Find(shared, error.Code)
            ?? modules.All
                .Select(module => Find(factory.Create(module.Module.Descriptor.Texts), ModuleKeyPrefix + error.Code))
                .FirstOrDefault(found => found is not null)
            ?? shared[ErrorCodes.Unexpected].Value;
        return string.Format(CultureInfo.CurrentCulture, text, error.Args);
    }

    private static string? Find(IStringLocalizer texts, string key) =>
        texts[key] is { ResourceNotFound: false } text ? text.Value : null;
}
