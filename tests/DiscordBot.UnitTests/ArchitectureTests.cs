using Discord.Interactions;
using DiscordBot.Abstractions.Commands;

namespace DiscordBot.UnitTests;

public sealed class ArchitectureTests
{
    private static readonly string[] _allowedReferences = ["DiscordBot.Abstractions", "DiscordBot.Web.Shared"];

    [Fact]
    public void Modules_only_reference_the_shared_projects()
    {
        Assert.NotEmpty(ProjectAssemblies.Modules);
        foreach (var module in ProjectAssemblies.Modules)
        {
            var references = module.GetReferencedAssemblies()
                .Select(reference => reference.Name!)
                .Where(name => name.StartsWith("DiscordBot.", StringComparison.Ordinal));
            Assert.Empty(references.Except(_allowedReferences));
        }
    }

    [Fact]
    public void All_commands_are_blocked_while_their_module_is_disabled()
    {
        var commands = ProjectAssemblies.Modules
            .SelectMany(module => module.GetTypes())
            .Where(type => type.IsAssignableTo(typeof(IInteractionModuleBase)))
            .ToList();
        Assert.NotEmpty(commands);
        Assert.All(commands, type => Assert.True(type.IsSubclassOf(typeof(BotInteractionModule)), type.FullName));
    }
}
