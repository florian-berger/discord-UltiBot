using Discord;
using Discord.Interactions;
using DiscordBot.Abstractions.Commands;
using DiscordBot.Abstractions.Localization;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Core;
using DiscordBot.Core.Modules;
using DiscordBot.Gateway;
using DiscordBot.Gateway.Commands;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace DiscordBot.UnitTests;

public sealed class CommandCatalogTests : IAsyncLifetime
{
    private const int MaxDescriptionLength = 100;

    private readonly IModuleStateService _states = Substitute.For<IModuleStateService>();
    private ServiceProvider _services = null!;
    private CommandCatalog _catalog = null!;

    public async ValueTask InitializeAsync()
    {
        // The real registration, but nothing is started, so there is no connection to Discord.
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new("ConnectionStrings:Default", "Host=unused")])
            .Build();
        services.AddLogging();
        services.AddBotCore(configuration);
        services.AddDiscordGateway();
        services.AddSingleton(_states);
        foreach (var module in ProjectAssemblies.CreateModules())
        {
            module.ConfigureServices(services, configuration);
            services.AddSingleton(new RegisteredModule(module, ModuleAvailability.Available));
        }

        _services = services.BuildServiceProvider();
        _catalog = _services.GetRequiredService<CommandCatalog>();
        await _catalog.LoadAsync();
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public void Descriptions_exist_in_all_languages_and_match_the_code()
    {
        var localization = _services.GetRequiredService<CommandLocalizationManager>();
        var interactions = _services.GetRequiredService<InteractionService>();
        var described = new List<(string[] Path, string Description)>();
        foreach (var command in interactions.SlashCommands)
        {
            string[] group = command.Module.SlashGroupName is { } name ? [name] : [];
            string[] path = [.. group, command.Name];
            described.Add((path, command.Description));
            described.AddRange(command.FlattenedParameters.Select(parameter =>
                ((string[])[.. path, parameter.Name], parameter.Description)));
            if (group.Length > 0)
            {
                described.Add((group, command.Module.Description));
            }
        }

        Assert.NotEmpty(described);
        Assert.All(described, item =>
        {
            var texts = localization.GetAllDescriptions(item.Path, LocalizationTarget.Command);
            Assert.Equal(SupportedLanguages.All.SelectMany(language => language.DiscordLocales).Order(), texts.Keys.Order());
            Assert.Equal(item.Description, texts["en-US"]);
            Assert.All(
                SupportedLanguages.All.Skip(1).SelectMany(language => language.DiscordLocales),
                locale => Assert.NotEqual(texts["en-US"], texts[locale]));
            Assert.All(texts.Values, text => Assert.InRange(text.Length, 1, MaxDescriptionLength));
        });
    }

    [Fact]
    public void Only_commands_of_the_given_modules_are_returned()
    {
        Assert.Empty(_catalog.GetCommandModules(new HashSet<string>()));

        var module = Assert.Single(_catalog.GetCommandModules(new HashSet<string> { "announcements" }));
        Assert.Equal("announce", Assert.Single(module.SlashCommands).Name);
        Assert.Equal("announcements", _catalog.FindModuleId(module));
    }

    [Theory]
    [InlineData(true, 5UL, null)]
    [InlineData(false, 5UL, ErrorCodes.ModuleDisabled)]
    [InlineData(true, null, ErrorCodes.ModuleNotFound)]
    public async Task Commands_only_run_in_guilds_where_their_module_is_enabled(
        bool enabled, ulong? guildId, string? expectedError)
    {
        _states.IsEnabledAsync(5, "announcements", Arg.Any<CancellationToken>()).Returns(enabled);
        var context = Substitute.For<IInteractionContext>();
        context.Interaction.GuildId.Returns(guildId);
        var command = _services.GetRequiredService<InteractionService>().SlashCommands
            .Single(command => command.Name == "announce");

        // The attribute as Discord.Net has found it, which also proves that it is inherited from the base class.
        var precondition = Assert.IsType<RequireEnabledModuleAttribute>(Assert.Single(command.Module.Preconditions));
        var result = await precondition.CheckRequirementsAsync(context, command, _services);

        Assert.Equal(expectedError, result.ErrorReason);
        Assert.Equal(expectedError is null, result.IsSuccess);
    }

    [Fact]
    public void The_hash_depends_on_the_modules_and_is_stable()
    {
        var none = _catalog.ComputeHash(new HashSet<string>());
        var announcements = _catalog.ComputeHash(new HashSet<string> { "announcements" });

        Assert.NotEqual(none, announcements);
        Assert.Equal(announcements, _catalog.ComputeHash(new HashSet<string> { "announcements" }));
    }
}
