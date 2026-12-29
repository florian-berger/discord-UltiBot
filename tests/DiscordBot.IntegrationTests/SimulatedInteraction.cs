using System.Globalization;
using System.Reflection;
using Discord;
using Discord.Interactions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace DiscordBot.IntegrationTests;

/// <summary>Lets Discord.Net handle interactions as if they came from Discord.</summary>
public static class SimulatedInteraction
{
    public const string Avatar = "https://cdn.example.com/avatar.png";

    public sealed record Reply(string? Text, string? EditButtonId, Modal? Form);

    /// <summary>The user is an admin, but cannot see the hidden channel.</summary>
    public static async Task<Reply> ExecuteAsync(TestBot bot, IDiscordInteraction interaction, ulong userId = 1)
    {
        var user = Substitute.For<IGuildUser>();
        user.Id.Returns(userId);
        user.GuildId.Returns(TestBot.GuildId);
        user.DisplayName.Returns("User");
        user.GetDisplayAvatarUrl().ReturnsForAnyArgs(Avatar);
        user.RoleIds.Returns([TestBot.AdminRoleId]);
        interaction.GuildId.Returns(TestBot.GuildId);
        interaction.User.Returns(user);
        var responded = false;
        interaction.HasResponded.Returns(_ => responded);
        interaction.WhenForAnyArgs(call => call.DeferAsync()).Do(_ => responded = true);
        var context = new InteractionContext(Substitute.For<IDiscordClient>(), interaction);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de");

        await using var scope = bot.Services.CreateAsyncScope();
        var result = await bot.Get<InteractionService>().ExecuteCommandAsync(context, scope.ServiceProvider);
        Assert.True(result.IsSuccess, $"{result.ErrorReason} {(result as ExecuteResult?)?.Exception}");

        string? text = null;
        string? button = null;
        Modal? form = null;
        foreach (var argument in interaction.ReceivedCalls().SelectMany(call => call.GetArguments()))
        {
            switch (argument)
            {
                case string value:
                    text = value;
                    break;
                case MessageComponent components:
                    button = components.Components.OfType<ActionRowComponent>()
                        .SelectMany(row => row.Components).OfType<ButtonComponent>().Single().CustomId;
                    break;
                case Modal modal:
                    form = modal;
                    break;
            }
        }

        return new Reply(text, button, form);
    }

    /// <param name="path">For example "rss add".</param>
    public static ISlashCommandInteraction Command(
        ulong channelId, string path, params (string Name, object Value)[] options)
    {
        var names = path.Split(' ');
        List<IApplicationCommandInteractionDataOption> level =
            [.. options.Select(option => Option(
                option.Name,
                option.Value is IUser ? ApplicationCommandOptionType.User : ApplicationCommandOptionType.String,
                option.Value))];
        foreach (var name in names.Skip(1).Reverse())
        {
            level = [Option(name, ApplicationCommandOptionType.SubCommand, null, level)];
        }

        var data = Substitute.For<IApplicationCommandInteractionData>();
        data.Name.Returns(names[0]);
        data.Options.Returns(level);
        var interaction = Substitute.For<ISlashCommandInteraction>();
        interaction.ChannelId.Returns(channelId);
        interaction.Data.Returns(data);
        return interaction;
    }

    public static IComponentInteraction Button(string customId)
    {
        var data = Substitute.For<IComponentInteractionData>();
        data.CustomId.Returns(customId);
        data.Type.Returns(ComponentType.Button);
        var interaction = Substitute.For<IComponentInteraction>();
        interaction.Data.Returns(data);
        return interaction;
    }

    /// <summary>A form that was filled in and sent.</summary>
    public static IModalInteraction Form(string customId, params (string Id, string? Value)[] inputs)
    {
        var components = inputs.Select(input =>
        {
            var component = Substitute.For<IComponentInteractionData>();
            component.CustomId.Returns(input.Id);
            component.Type.Returns(ComponentType.TextInput);
            component.Value.Returns(input.Value ?? "");
            return component;
        }).ToArray();
        var interaction = Substitute.For<IModalInteraction>();
        interaction.Data.CustomId.Returns(customId);
        interaction.Data.Components.Returns(components);
        return interaction;
    }

    /// <summary>What Discord would suggest for a parameter of a command.</summary>
    public static async Task<List<AutocompleteResult>> SuggestAsync(
        TestBot bot, string group, string command, string parameter, string text)
    {
        var current = CreateOption(ApplicationCommandOptionType.String, parameter, text, true);
        var data = Substitute.For<IAutocompleteInteractionData>();
        data.CommandName.Returns(group);
        data.Current.Returns(current);
        data.Options.Returns([CreateOption(ApplicationCommandOptionType.SubCommand, command, null, false), current]);
        var interaction = Substitute.For<IAutocompleteInteraction>();
        interaction.Data.Returns(data);
        await ExecuteAsync(bot, interaction);
        return [.. interaction.ReceivedCalls().SelectMany(call => call.GetArguments())
            .OfType<IEnumerable<AutocompleteResult>>().Single()];
    }

    /// <summary>Discord.Net does not offer a public constructor.</summary>
    private static AutocompleteOption CreateOption(
        ApplicationCommandOptionType type, string name, object? value, bool focused) =>
        (AutocompleteOption)Activator.CreateInstance(
            typeof(AutocompleteOption), BindingFlags.Instance | BindingFlags.NonPublic, null,
            [type, name, value, focused], null)!;

    private static IApplicationCommandInteractionDataOption Option(
        string name, ApplicationCommandOptionType type, object? value,
        IReadOnlyCollection<IApplicationCommandInteractionDataOption>? options = null)
    {
        var option = Substitute.For<IApplicationCommandInteractionDataOption>();
        option.Name.Returns(name);
        option.Type.Returns(type);
        option.Value.Returns(value);
        option.Options.Returns(options ?? []);
        return option;
    }
}
