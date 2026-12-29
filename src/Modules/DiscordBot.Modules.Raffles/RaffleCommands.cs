using System.Globalization;
using System.Text;
using Discord;
using Discord.Interactions;
using DiscordBot.Abstractions.Commands;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Results;
using DiscordBot.Modules.Raffles.Data;
using DiscordBot.Modules.Raffles.Resources;
using Microsoft.Extensions.Localization;

namespace DiscordBot.Modules.Raffles;

/// <summary>The input of the form. Discord shows the translated form from <see cref="RaffleInteractions"/>.</summary>
public sealed class RaffleForm : IModal
{
    // Required by the interface, but not used.
    public string Title => "Raffle";

    [ModalTextInput("name")]
    public string? Name { get; set; }

    [ModalTextInput("description")]
    public string? Description { get; set; }

    [ModalTextInput("winners")]
    public string? Winners { get; set; }

    [ModalTextInput("end")]
    public string? End { get; set; }

    [ModalTextInput("image")]
    public string? ImageUrl { get; set; }
}

/// <summary>Shared by the command and the "Edit again" button.</summary>
public abstract class RaffleInteractions(
    RaffleService raffles, IGuildSettings settings, TimeProvider time, IStringLocalizer<Texts> texts) : BotInteractionModule
{
    protected const string FormId = "raffles:form:";
    protected const string EditId = "raffles:edit:";

    protected async Task OpenFormAsync(ulong channelId, string draftId, RaffleInput input)
    {
        // Checked early, so that nobody writes a text that cannot be posted.
        var actor = GetActor();
        var access = await raffles.CheckAccessAsync(actor, channelId);
        if (!access.Succeeded)
        {
            await ReplyWithErrorAsync(access.Error);
            return;
        }

        var zone = (await settings.GetAsync(actor.GuildId)).TimeZone;
        var example = TimeZoneInfo.ConvertTime(time.GetUtcNow().AddDays(7), zone).Date.AddHours(20)
            .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        await RespondWithModalAsync(new ModalBuilder(texts["Form.Title"], $"{FormId}{channelId}:{draftId}")
            .AddTextInput(texts["Name"], "name",
                maxLength: RaffleInput.MaxNameLength, required: true, value: input.Name)
            .AddTextInput(texts["Description"], "description", TextInputStyle.Paragraph,
                maxLength: RaffleInput.MaxDescriptionLength, required: true, value: input.Description)
            .AddTextInput(texts["Form.Winners", RaffleInput.MaxWinners], "winners",
                maxLength: 2, required: true, value: input.Winners ?? "1")
            .AddTextInput(texts["Form.End", zone.Id], "end", placeholder: texts["Form.End.Example", example],
                maxLength: 50, required: true, value: input.End)
            .AddTextInput(texts["Image"], "image", placeholder: "https://",
                maxLength: ImageUrls.MaxLength, required: false, value: input.ImageUrl)
            .Build());
    }
}

// The descriptions here are what Discord shows for unsupported languages. They equal the English ones in Commands.resx.
[Group("raffle", "Raffles of this server")]
public sealed class RaffleCommands(
    RaffleService raffles, IGuildSettings settings, TimeProvider time, IStringLocalizer<Texts> texts)
    : RaffleInteractions(raffles, settings, time, texts)
{
    private const int MaxNameLength = 60;

    // Reserves space for the note about further raffles.
    private const int MaxListLength = 1850;

    private readonly RaffleService _raffles = raffles;
    private readonly IStringLocalizer<Texts> _texts = texts;

    [SlashCommand("create", "Creates a raffle with a form")]
    public Task CreateAsync(
        [Summary("channel", "Where to post it, otherwise in the current channel")]
        [ChannelTypes(ChannelType.Text, ChannelType.News)]
        IGuildChannel? channel = null) =>
        OpenFormAsync(
            channel?.Id ?? Context.Interaction.ChannelId ?? 0, FormDrafts.CreateId(), new RaffleInput());

    [SlashCommand("list", "Shows the running raffles")]
    public async Task ListAsync()
    {
        await DeferAsync(ephemeral: true);
        var found = await _raffles.GetListAsync(GetActor(), finished: false);
        await (found.Succeeded ? ReplyPrivatelyAsync(CreateList(found.Value.Raffles)) : ReplyWithErrorAsync(found.Error));
    }

    [SlashCommand("end", "Ends a raffle now and draws the winners")]
    public async Task EndAsync(
        [Summary("raffle", "Choose one of the suggested raffles"), Autocomplete]
        string raffle)
    {
        await DeferAsync(ephemeral: true);
        await ReplyAsync(await _raffles.EndAsync(GetActor(), GetId(raffle)), "Ended");
    }

    [SlashCommand("cancel", "Cancels a raffle without drawing winners")]
    public async Task CancelAsync(
        [Summary("raffle", "Choose one of the suggested raffles"), Autocomplete]
        string raffle)
    {
        await DeferAsync(ephemeral: true);
        await ReplyAsync(await _raffles.CancelAsync(GetActor(), GetId(raffle)), "Cancelled");
    }

    [SlashCommand("reroll", "Draws someone else instead of a winner")]
    public async Task RerollAsync(
        [Summary("raffle", "Choose one of the suggested raffles"), Autocomplete]
        string raffle,
        [Summary("user", "The winner to replace, required if there are several")]
        IUser? user = null)
    {
        await DeferAsync(ephemeral: true);
        var winner = await _raffles.RerollAsync(GetActor(), GetId(raffle), user?.Id);
        await (winner.Succeeded
            ? ReplyPrivatelyAsync(_texts["Rerolled", Discord.Format.Sanitize(winner.Value)])
            : ReplyWithErrorAsync(winner.Error));
    }

    [AutocompleteCommand("raffle", "end")]
    public Task SuggestForEndAsync() => SuggestAsync(finished: false, _ => true);

    [AutocompleteCommand("raffle", "cancel")]
    public Task SuggestForCancelAsync() => SuggestAsync(finished: false, raffle => raffle.Status == RaffleStatus.Active);

    [AutocompleteCommand("raffle", "reroll")]
    public Task SuggestForRerollAsync() =>
        SuggestAsync(finished: true, raffle => raffle.Status == RaffleStatus.Completed && raffle.Entries > 0);

    private async Task SuggestAsync(bool finished, Func<RaffleInfo, bool> isPossible)
    {
        var interaction = (IAutocompleteInteraction)Context.Interaction;
        var search = interaction.Data.Current.Value?.ToString() ?? "";
        var found = await _raffles.GetListAsync(GetActor(), finished, search: search);
        await interaction.RespondAsync((found.Value?.Raffles ?? [])
            .Where(isPossible)
            .Take(SlashCommandBuilder.MaxOptionsCount)
            .Select(raffle => new AutocompleteResult(
                $"{Shorten(raffle.Name)} (#{Shorten(raffle.ChannelName, 30)})",
                raffle.Id.ToString(CultureInfo.InvariantCulture))));
    }

    private Task ReplyAsync(Result result, string success) =>
        result.Succeeded ? ReplyPrivatelyAsync(_texts[success]) : ReplyWithErrorAsync(result.Error);

    /// <summary>Without choosing a suggestion, Discord sends the typed text. There is no raffle with the ID 0.</summary>
    private static long GetId(string raffle) =>
        long.TryParse(raffle, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;

    private string CreateList(IReadOnlyList<RaffleInfo> all)
    {
        if (all.Count == 0)
        {
            return _texts["Active.Empty"];
        }

        var list = new StringBuilder();
        for (var index = 0; index < all.Count; index++)
        {
            var raffle = all[index];
            var line = _texts[
                raffle.Status == RaffleStatus.Drawn ? "List.LineDrawn" : "List.Line",
                Discord.Format.Bold(Discord.Format.Sanitize(Shorten(raffle.Name))),
                raffle.Url ?? "", raffle.Entries,
                TimestampTag.FormatFromDateTimeOffset(raffle.EndsAt, TimestampTagStyles.Relative)].Value;
            if (list.Length + line.Length > MaxListLength)
            {
                return list.Append(_texts["List.More", all.Count - index]).ToString();
            }

            list.Append("- ").Append(line).Append('\n');
        }

        return list.ToString();
    }

    private static string Shorten(string text, int maxLength = MaxNameLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        // Never cut an emoji into halves.
        var end = char.IsHighSurrogate(text[maxLength - 2]) ? maxLength - 2 : maxLength - 1;
        return $"{text[..end]}…";
    }
}

/// <summary>Forms and buttons. Outside of the command group, because its name would become part of the custom IDs.</summary>
public sealed class RaffleButtons(
    RaffleService raffles, RaffleEntryService entries, FormDrafts drafts, IGuildSettings settings, TimeProvider time,
    IStringLocalizer<Texts> texts) : RaffleInteractions(raffles, settings, time, texts)
{
    private const string LeaveId = "raffles:leave:";

    private readonly RaffleService _raffles = raffles;
    private readonly IStringLocalizer<Texts> _texts = texts;

    [ComponentInteraction(EditId + "*:*")]
    public Task EditAgainAsync(ulong channelId, string draftId) =>
        drafts.Find<RaffleInput>(Context.User.Id, draftId) is { } input
            ? OpenFormAsync(channelId, draftId, input)
            : ReplyWithErrorAsync(FormDrafts.Expired);

    [ModalInteraction(FormId + "*:*")]
    public async Task CreateAsync(ulong channelId, string draftId, RaffleForm form)
    {
        await DeferAsync(ephemeral: true);

        // Kept before creating, so that the text is not even lost if something unexpected happens.
        var input = new RaffleInput(form.Name, form.Description, form.Winners, form.End, form.ImageUrl);
        drafts.Save(Context.User.Id, draftId, input);
        var created = await _raffles.CreateAsync(GetActor(), channelId, input);
        if (!created.Succeeded)
        {
            await ReplyWithFormErrorAsync(created.Error, $"{EditId}{channelId}:{draftId}");
            return;
        }

        // The button of an earlier error message must not create the same raffle again.
        drafts.Remove<RaffleInput>(Context.User.Id, draftId);
        await ReplyPrivatelyAsync(_texts["Created", MentionUtils.MentionChannel(channelId), created.Value.Url!]);
    }

    [ComponentInteraction(RaffleMessages.EnterId + "*")]
    public async Task EnterAsync(long raffleId)
    {
        await DeferAsync(ephemeral: true);
        var entered = await entries.EnterAsync(
            Context.Interaction.GuildId ?? 0, Context.User.Id,
            (Context.User as IGuildUser)?.DisplayName ?? Context.User.GlobalName ?? Context.User.Username, raffleId);
        if (!entered.Succeeded)
        {
            await ReplyWithErrorAsync(entered.Error);
        }
        else if (entered.Value.IsNew)
        {
            await ReplyPrivatelyAsync(_texts[
                "Entered", TimestampTag.FormatFromDateTimeOffset(entered.Value.EndsAt, TimestampTagStyles.Relative)]);
        }
        else
        {
            await ReplyPrivatelyAsync(
                _texts["Entered.Already"],
                new ComponentBuilder()
                    .WithButton(_texts["Leave"], $"{LeaveId}{raffleId}", ButtonStyle.Secondary)
                    .Build());
        }
    }

    [ComponentInteraction(LeaveId + "*")]
    public async Task LeaveAsync(long raffleId)
    {
        await DeferAsync(ephemeral: true);
        var left = await entries.LeaveAsync(Context.Interaction.GuildId ?? 0, Context.User.Id, raffleId);
        await (left.Succeeded ? ReplyPrivatelyAsync(_texts["Left"]) : ReplyWithErrorAsync(left.Error));
    }
}
