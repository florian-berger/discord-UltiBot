# Contributing

Bug reports, translations, new modules and improvements are welcome. For larger changes, please open an issue or a discussion first, so that nobody works on something that does not fit.

**Security problems:** please do not describe them in a public issue. Report them privately as described in [SECURITY.md](SECURITY.md).

Contributions are published under the license of the project, the [AGPL-3.0](LICENSE).

- [Before a pull request](#before-a-pull-request)
- [Using AI](#using-ai)
- [Where things are](#where-things-are)
- [Rules for the code](#rules-for-the-code)
- [Writing a module](#writing-a-module)
- [Adding a language](#adding-a-language)

## Before a pull request

How to run the app is described in the [README](README.md#development). Use a separate Discord application and a test server for development, not your real bot.

These checks must pass. GitHub runs them as well:

```shell
dotnet build DiscordBot.slnx
dotnet format DiscordBot.slnx --verify-no-changes    # without the option, it fixes the formatting
dotnet test --solution DiscordBot.slnx               # needs Docker, but no connection to Discord
```

- Warnings count as errors.
- New behavior needs a test. Permissions always need one.
- Texts must exist in all languages. If you do not speak one of them, write that in the pull request.
- New packages need a license from [allowed-licenses.json](.github/allowed-licenses.json). Their versions are in `Directory.Packages.props`.
- Never commit tokens or your `.env`.

## Using AI

You may use AI tools for your contribution, but only if you understand what the result does and why.

- **You are responsible for everything you commit**, no matter who or what wrote it. This includes errors, security problems and the licenses of copied code.
- Read and test the changes yourself before you open a pull request.
- Be ready to explain your changes and to answer questions about them in the review.

Pull requests whose authors cannot explain them may be closed.

## Where things are

| Project | Content |
|---|---|
| `src/DiscordBot.Abstractions` | What modules build on: permissions, messages, database, jobs, languages |
| `src/DiscordBot.Core` | Servers, permissions, settings, audit log, encryption |
| `src/DiscordBot.Gateway` | Connection to Discord and registration of commands |
| `src/DiscordBot.Web.Shared` | Website components that modules can use |
| `src/DiscordBot.Host` | The website and the start of the app |
| `src/Modules/*` | One project per module |
| `tests/DiscordBot.UnitTests` | Fast tests without a database |
| `tests/DiscordBot.IntegrationTests` | The real app with a real database and a simulated Discord |

## Rules for the code

These rules protect the servers and data of the users:

1. **Services check permissions, not pages or commands.** Every public method of a service receives an `Actor` and first calls `IModuleAuthorizer`. A page can stay open for hours after someone has lost a role.
2. **Hidden channels stay hidden.** Users only post where `IGuildDirectory.CheckPostable` allows it. Before showing a channel, ask `FindVisibleChannel`. An unknown and a hidden channel lead to the same error.
3. **Always filter by server.** IDs come from the browser, so load entries with their ID *and* `actor.GuildId`.
4. **Nobody is notified by accident.** Messages notify nobody unless `OutgoingMessage.Mentions` is set. For roles, use `CheckMentionable` and `WithRoleMentions`.
5. **Texts from outside are not trusted.** Use `ForeignText.Escape` for names, titles and everything else that is not meant to contain formatting.
6. **Errors are codes.** Services return `Result` with an `Error`. The page or the command translates it.
7. **Images** sent to Discord get a timestamp with `ImageUrls.WithTimestamp`, otherwise Discord may show an old version.
8. **Time** comes from the injected `TimeProvider`, so that tests can change it.

## Writing a module

A module is a project of its own. It may only reference `DiscordBot.Abstractions` and `DiscordBot.Web.Shared`, which a test checks.

This guide builds a small but complete module: the command `/greet` and a page on the website, both posting a greeting in a channel. The [Announcements module](src/Modules/DiscordBot.Modules.Announcements) is a good example of a real one.

### 1. Create the project

`src/Modules/DiscordBot.Modules.Greetings/DiscordBot.Modules.Greetings.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk.Razor">
  <ItemGroup>
    <ProjectReference Include="../../DiscordBot.Abstractions/DiscordBot.Abstractions.csproj" />
    <ProjectReference Include="../../DiscordBot.Web.Shared/DiscordBot.Web.Shared.csproj" />
  </ItemGroup>
</Project>
```

`src/Modules/DiscordBot.Modules.Greetings/GreetingsModule.cs`:

```csharp
using DiscordBot.Abstractions.Modules;
using DiscordBot.Modules.Greetings.Resources;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordBot.Modules.Greetings;

public sealed class GreetingsModule : IBotModule
{
    // Used in the database and in addresses, so never change it later.
    public const string Id = "greetings";

    public ModuleDescriptor Descriptor { get; } = new(Id, MudBlazor.Icons.Material.Filled.WavingHand, typeof(Texts));

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration) =>
        services.AddScoped<GreetingService>();
}
```

If the module needs credentials, also implement `GetAvailability`, as in [TwitchModule.cs](src/Modules/DiscordBot.Modules.Twitch/TwitchModule.cs). Without them, the website then explains why the module is unavailable.

### 2. Make it known

| File | Change |
|---|---|
| `DiscordBot.slnx` | Add the project to the folder `/src/Modules/` |
| `src/DiscordBot.Host/DiscordBot.Host.csproj` | Add a `ProjectReference` |
| `src/DiscordBot.Host/Program.cs` | Add `builder.AddBotModule<GreetingsModule>();`. The order there is the order on the website |
| `Dockerfile` | Add a `COPY` line for the project file, like for the other modules |

The tests find the module by themselves.

### 3. Add the texts

The class `Texts` only marks where the texts are. `src/Modules/DiscordBot.Modules.Greetings/Resources/Texts.cs`:

```csharp
namespace DiscordBot.Modules.Greetings.Resources;

/// <summary>Marker for the texts of this module.</summary>
public sealed class Texts;
```

The texts themselves are in `.resx` files next to it. Copy the files of another module and replace the entries. `Texts.resx` and `Commands.resx` are English, `Texts.de.resx` and `Commands.de.resx` German.

`Texts.resx`:

| Key | English | Purpose |
|---|---|---|
| `Module.Name` | Greetings | Required |
| `Module.Description` | Greets everyone in a channel | Required |
| `Greeting` | {0} says hello! | The message |
| `Send` | Send greeting | Button |
| `Sent` | The greeting has been posted. | Confirmation |
| `Audit.greetings.sent` | Greeting sent | Name of the action in the audit log |

Error codes of your own get a text with the prefix `Error.`, for example `Error.greetings.too_many`.

`Commands.resx` contains the descriptions of the commands and their parameters. Command names are not translated. The English texts must equal those in the code:

| Key | English |
|---|---|
| `greet.description` | Posts a greeting |
| `greet.channel.description` | Where to post it, otherwise in the current channel |

### 4. Write the service

All the work happens here, so the website and the command behave in the same way. `src/Modules/DiscordBot.Modules.Greetings/GreetingService.cs`:

```csharp
using System.Globalization;
using DiscordBot.Abstractions.Auditing;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Modules.Greetings.Resources;
using Microsoft.Extensions.Localization;

namespace DiscordBot.Modules.Greetings;

public sealed class GreetingService(
    IModuleAuthorizer authorizer,
    IGuildDirectory guilds,
    IGuildSettings settings,
    IDiscordPublisher publisher,
    IAuditLog auditLog,
    IStringLocalizer<Texts> texts)
{
    public async Task<Result> SendAsync(
        Actor actor, ulong channelId, CancellationToken cancellationToken = default)
    {
        var authorization = await authorizer.AuthorizeModuleAsync(actor, GreetingsModule.Id, cancellationToken);
        if (!authorization.Succeeded)
        {
            return authorization;
        }

        var channel = guilds.CheckPostable(actor, channelId);
        if (!channel.Succeeded)
        {
            return channel.Error;
        }

        // Everyone can see the message, so it uses the language of the server. This only affects this method.
        CultureInfo.CurrentUICulture = (await settings.GetAsync(actor.GuildId, cancellationToken)).Language.Culture;
        var text = texts["Greeting", ForeignText.Escape(actor.DisplayName, 100)];
        var sent = await publisher.SendAsync(
            actor.GuildId, channelId, new OutgoingMessage(Text: text), cancellationToken: cancellationToken);
        if (!sent.Succeeded)
        {
            return sent.Error;
        }

        // IDs as text, because they are too large for numbers in JSON. Not cancelled, as the message is already visible.
        await auditLog.RecordAsync(
            actor, "greetings.sent", new { channel = channelId.ToString(CultureInfo.InvariantCulture) },
            CancellationToken.None);
        return Result.Success;
    }
}
```

### 5. Add the command

Commands derive from `BotInteractionModule`. It blocks them while the module is turned off and answers so that only the user sees it. `src/Modules/DiscordBot.Modules.Greetings/GreetingCommands.cs`:

```csharp
using Discord;
using Discord.Interactions;
using DiscordBot.Abstractions.Commands;
using DiscordBot.Modules.Greetings.Resources;
using Microsoft.Extensions.Localization;

namespace DiscordBot.Modules.Greetings;

public sealed class GreetingCommands(GreetingService greetings, IStringLocalizer<Texts> texts) : BotInteractionModule
{
    [SlashCommand("greet", "Posts a greeting")]
    public async Task GreetAsync(
        [Summary("channel", "Where to post it, otherwise in the current channel")]
        [ChannelTypes(ChannelType.Text, ChannelType.News)]
        IGuildChannel? channel = null)
    {
        // Discord expects an answer within 3 seconds. This gives us more time.
        await DeferAsync(ephemeral: true);
        var sent = await greetings.SendAsync(GetActor(), channel?.Id ?? Context.Interaction.ChannelId ?? 0);
        await (sent.Succeeded ? ReplyPrivatelyAsync(texts["Sent"]) : ReplyWithErrorAsync(sent.Error));
    }
}
```

Start the custom IDs of buttons and forms with the module ID, such as `greetings:again:`, so that they cannot collide with those of other modules.

### 6. Add the page

`src/Modules/DiscordBot.Modules.Greetings/_Imports.razor`:

```razor
@using DiscordBot.Modules.Greetings.Resources
@using DiscordBot.Web.Shared
@using Microsoft.AspNetCore.Components
@using Microsoft.AspNetCore.Components.Web
@using Microsoft.Extensions.Localization
@using MudBlazor
```

The address must be `/dashboard/{GuildId:long}/` followed by the module ID, because the navigation leads there. `src/Modules/DiscordBot.Modules.Greetings/Pages/GreetingsPage.razor`:

```razor
@page "/dashboard/{GuildId:long}/greetings"
@inject DashboardActions Actions
@inject GreetingService Greetings
@inject IStringLocalizer<Texts> Texts

<GuildModulePage GuildId="(ulong)GuildId" ModuleId="@GreetingsModule.Id" Title="@Texts["Module.Name"]">
  <MudPaper Class="pa-4 fields">
    <ChannelPicker GuildId="(ulong)GuildId" @bind-Value="_channelId" />
    <div>
      <MudButton Variant="Variant.Filled" Color="Color.Primary" OnClick="SendAsync"
                 Disabled="@(_sending || _channelId is null)">
        @Texts["Send"]
      </MudButton>
    </div>
  </MudPaper>
</GuildModulePage>

@code {
  private ulong? _channelId;
  private bool _sending;

  [Parameter] public long GuildId { get; set; }

  private async Task SendAsync()
  {
    if (_channelId is { } channelId)
    {
      _sending = true;
      await Actions.RunAsync(
        (ulong)GuildId, actor => Greetings.SendAsync(actor, channelId), Texts["Sent"]);
      _sending = false;
    }
  }
}
```

`GuildModulePage` only shows its content to users who may use the module. `DashboardActions` determines the current roles of the user for every action and shows errors.

The website allows no scripts and no styles from other servers. Use the components of [MudBlazor](https://mudblazor.com).

### 7. Write the documentation

Each module brings its help page for users, in one file per language: `Docs/en.md` and `Docs/de.md`. Start without a heading. The website adds the title and a table of all commands.

To mention a setting, use a placeholder such as `{{raffles_retention_days}}`. The available ones are in [TextPlaceholders.cs](src/DiscordBot.Host/Content/TextPlaceholders.cs).

### 8. Test it

`TestBot` starts the real app with a simulated Discord. Channel 301 is visible to everyone, 302 is hidden. `tests/DiscordBot.IntegrationTests/GreetingTests.cs`:

```csharp
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Modules.Greetings;
using Microsoft.Extensions.DependencyInjection;

namespace DiscordBot.IntegrationTests;

public sealed class GreetingTests(PostgreSqlFixture database)
{
    [Fact]
    public async Task Only_allowed_users_can_greet_and_only_in_channels_open_to_them()
    {
        await using var bot = await TestBot.StartAsync(database);
        await bot.JoinAsync();
        await bot.Get<IModuleStateService>().SetEnabledAsync(TestBot.Admin(), GreetingsModule.Id, true);
        await using var scope = bot.Services.CreateAsyncScope();
        var greetings = scope.ServiceProvider.GetRequiredService<GreetingService>();
        async Task<string?> SendAsync(Actor actor, ulong channel) =>
            (await greetings.SendAsync(actor, channel)).Error?.Code;

        Assert.Equal(ErrorCodes.AccessDenied, await SendAsync(TestBot.Member(), 301));
        Assert.Equal(ErrorCodes.ChannelNotFound, await SendAsync(TestBot.Admin(), 302));
        Assert.Empty(bot.Publisher.Sent);

        Assert.Null(await SendAsync(TestBot.Admin(), 301));
        Assert.Single(bot.Publisher.Sent);
    }
}
```

Other tests check automatically that the texts and the documentation are complete in all languages. Finally, turn on the module on your test server and try it on the website and in Discord.

### If the module stores data

1. Create a context that derives from `BotDbContext`, with a schema of its own, and the class for `dotnet ef` below it. See [AnnouncementsDbContext.cs](src/Modules/DiscordBot.Modules.Announcements/Data/AnnouncementsDbContext.cs). Register it with `AddBotDbContext`.
2. Create the migration. The app applies it at the next start:

   ```shell
   dotnet tool restore
   dotnet ef migrations add Initial --project src/Modules/DiscordBot.Modules.Greetings --startup-project src/DiscordBot.Host --context GreetingsDbContext --output-dir Data/Migrations
   ```

   Never change a migration that has been published. Add a new one instead.
3. Register an `IModuleLifecycle` and delete everything of a server in `DeleteGuildDataAsync`. This is required, because the bot promises that to its users.
4. Do not keep personal data forever. Register an `ICleanupTask`, which runs once a day.
5. Describe the stored data in the templates for the privacy policy, in [legal/examples](legal/examples).

### If the module has settings

Settings are environment variables. For a new one, change these places:

| Place | Purpose |
|---|---|
| Options class of the module | Default value |
| `compose.yaml` | Passes the variable to the app |
| `.env.example` | Explains it to the operator |
| `ConfigurationValidator.cs` | Checks the value at the start |
| `TextPlaceholders.cs` | Only if the documentation mentions the value |

### If the module has numbers for the operator

Register an `IModuleStatistics`, and its numbers appear on the admin dashboard. It covers all servers, so labels must never contain names or content of a server. See [RssStatistics.cs](src/Modules/DiscordBot.Modules.Rss/RssStatistics.cs).

### If the module works in the background

Derive from `PeriodicJob` and register it with `AddHostedService`. `IModuleStateService.GetEnabledGuildsAsync` returns the servers to handle. Save the progress in the database, so that a restart neither loses nor repeats anything. The [FeedPoller](src/Modules/DiscordBot.Modules.Rss/FeedPoller.cs) is an example.

## Adding a language

This example adds French, with the code `fr`.

1. Add the language to [SupportedLanguages.cs](src/DiscordBot.Abstractions/Localization/SupportedLanguages.cs). The last part lists the matching [languages of Discord](https://discord.com/developers/docs/reference#locales):

   ```csharp
   new("fr", "Français", ["fr"]),
   ```

   If Discord does not offer the language, leave the list empty: `[]`. The website and public messages can still use it.
2. Copy every `.resx` file without a language code to `.fr.resx`, for example `Texts.resx` to `Texts.fr.resx`, and translate the values. The files are in the `Resources` folders of `Abstractions`, `Host`, `Web.Shared` and all modules.
3. Translate the documentation: copy every `en.md` below `src/**/Docs` to `fr.md`.
4. Translate the two templates in [legal/examples](legal/examples), for example `privacy.en.md` to `privacy.fr.md`.
5. The templates begin with a note such as `> Template.`. Add its translated beginning to `_templateNotes` in [LegalTexts.cs](src/DiscordBot.Host/Content/LegalTexts.cs), so that the dashboard can warn about unfinished legal texts.

Please note:

- Keep placeholders such as `{0}` and `{{session_days}}` unchanged. They may change their position.
- Discord allows at most 100 characters for descriptions of commands, and 45 for titles and labels of forms.
- Command names such as `/raffle create` stay English.
- Use an informal, friendly tone and short sentences.

`dotnet test --project tests/DiscordBot.UnitTests` lists everything that is missing. It does not need Docker.
