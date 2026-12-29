using DiscordBot.Host.Resources;
using Microsoft.Extensions.Localization;
using MudBlazor;

namespace DiscordBot.Host.Content;

/// <summary>Translates the built-in texts of MudBlazor, such as "Close".</summary>
public sealed class TranslatedMudLocalizer(IStringLocalizer<MudTexts> texts) : MudLocalizer
{
    public override LocalizedString this[string key] => texts[key];

    public override LocalizedString this[string key, params object[] arguments] => texts[key, arguments];
}
