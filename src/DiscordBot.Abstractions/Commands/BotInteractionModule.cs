using Discord;
using Discord.Interactions;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Localization;
using DiscordBot.Abstractions.Resources;
using DiscordBot.Abstractions.Results;
using Microsoft.Extensions.Localization;

namespace DiscordBot.Abstractions.Commands;

/// <summary>
/// Base for all slash commands, buttons and forms of a module. They only run while the module is enabled. Whether
/// the user may use the module is checked by the called service, not here.
/// </summary>
[RequireEnabledModule]
public abstract class BotInteractionModule : InteractionModuleBase<IInteractionContext>
{
    // Filled by Discord.Net.
    public IActorProvider Actors { get; set; } = null!;
    public IErrorLocalizer Errors { get; set; } = null!;
    public IStringLocalizer<CommandTexts> CommandTexts { get; set; } = null!;

    protected Actor GetActor() =>
        Actors.FromInteraction(GuildMember.From((IGuildUser)Context.User))
        ?? throw new InvalidOperationException($"Interaction from guild {Context.Interaction.GuildId}, which is unknown");

    /// <summary>Answers visibly only for the user, no matter whether the interaction was deferred.</summary>
    protected Task ReplyPrivatelyAsync(string text, MessageComponent? components = null) =>
        Context.Interaction.HasResponded
            ? FollowupAsync(text, ephemeral: true, components: components)
            : RespondAsync(text, ephemeral: true, components: components);

    protected Task ReplyWithErrorAsync(Error error) => ReplyPrivatelyAsync(Errors.Localize(error));

    /// <summary>Also offers to open the form again. Save the input in <see cref="FormDrafts"/> before.</summary>
    /// <param name="editButtonId">Custom ID that leads to the method opening the form.</param>
    protected Task ReplyWithFormErrorAsync(Error error, string editButtonId) =>
        ReplyPrivatelyAsync(
            Errors.Localize(error),
            new ComponentBuilder().WithButton(CommandTexts["EditAgain"], editButtonId).Build());
}
