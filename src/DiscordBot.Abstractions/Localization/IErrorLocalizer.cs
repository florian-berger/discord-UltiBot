using DiscordBot.Abstractions.Results;

namespace DiscordBot.Abstractions.Localization;

public interface IErrorLocalizer
{
    /// <summary>Text for an error in the current UI language.</summary>
    string Localize(Error error);
}
