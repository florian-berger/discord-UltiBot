using System.Globalization;
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Localization;
using DiscordBot.Abstractions.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DiscordBot.Gateway.Commands;

public sealed partial class InteractionHandler(
    DiscordSocketClient client,
    InteractionService interactions,
    IGuildSettings guildSettings,
    IErrorLocalizer errors,
    IServiceScopeFactory scopes,
    ILogger<InteractionHandler> logger)
{
    /// <summary>Runs in the background, because a slow command must not block the connection.</summary>
    public Task HandleAsync(SocketInteraction interaction)
    {
        _ = Task.Run(() => RunAsync(interaction));
        return Task.CompletedTask;
    }

    private async Task RunAsync(SocketInteraction interaction)
    {
        try
        {
            // All commands are registered per guild, so there is nothing to answer in direct messages.
            if (interaction.GuildId is not { } guildId)
            {
                return;
            }

            // The user's own language, because replies to interactions are only visible to them.
            var language = SupportedLanguages.FindByDiscordLocale(interaction.UserLocale)
                ?? (await guildSettings.GetAsync(guildId)).Language;
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = language.Culture;

            await using var scope = scopes.CreateAsyncScope();
            var context = new SocketInteractionContext(client, interaction);
            var result = await interactions.ExecuteCommandAsync(context, scope.ServiceProvider);
            if (!result.IsSuccess)
            {
                await ReplyWithErrorAsync(interaction, result);
            }
        }
        catch (Exception exception)
        {
            LogFailed(exception, interaction.Type, interaction.GuildId);
        }
    }

    private async Task ReplyWithErrorAsync(SocketInteraction interaction, IResult result)
    {
        var error = result.Error switch
        {
            // The reason is the error code of our own preconditions.
            InteractionCommandError.UnmetPrecondition => new Error(result.ErrorReason),
            // Buttons and commands of modules that no longer exist.
            InteractionCommandError.UnknownCommand => new Error(ErrorCodes.ModuleNotFound),
            _ => new Error(ErrorCodes.Unexpected),
        };
        if (error.Code == ErrorCodes.Unexpected)
        {
            LogFailed((result as ExecuteResult?)?.Exception, interaction.Type, interaction.GuildId, result.ErrorReason);
        }

        if (interaction is SocketAutocompleteInteraction autocomplete)
        {
            // Suggestions cannot show an error. The command itself reports it.
            if (!autocomplete.HasResponded)
            {
                await autocomplete.RespondAsync([]);
            }
        }
        else if (interaction.HasResponded)
        {
            await interaction.FollowupAsync(errors.Localize(error), ephemeral: true);
        }
        else
        {
            await interaction.RespondAsync(errors.Localize(error), ephemeral: true);
        }
    }

    [LoggerMessage(LogLevel.Error, "{Type} in guild {GuildId} failed: {Reason}")]
    private partial void LogFailed(
        Exception? exception, InteractionType type, ulong? guildId, string? reason = null);
}
