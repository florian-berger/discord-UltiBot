using Discord;
using Discord.Interactions;
using DiscordBot.Abstractions.Commands;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Results;
using DiscordBot.Modules.Announcements.Resources;
using Microsoft.Extensions.Localization;

namespace DiscordBot.Modules.Announcements;

/// <summary>The input of the form. Discord shows the translated form from <see cref="AnnouncementCommands"/>.</summary>
public sealed class AnnouncementForm : IModal
{
    // Required by the interface, but not used.
    public string Title => "Announcement";

    [ModalTextInput("title")]
    public string? Heading { get; set; }

    [ModalTextInput("description")]
    public string? Description { get; set; }

    [ModalTextInput("link")]
    public string? Link { get; set; }

    [ModalTextInput("thumbnail")]
    public string? ThumbnailUrl { get; set; }

    [ModalTextInput("color")]
    public string? Color { get; set; }
}

// The descriptions here are what Discord shows for unsupported languages. They equal the English ones in Commands.resx.
public sealed class AnnouncementCommands(
    AnnouncementService announcements, FormDrafts drafts, IStringLocalizer<Texts> texts) : BotInteractionModule
{
    private const string FormId = "announcements:form:";
    private const string EditId = "announcements:edit:";

    // The form has no space for the roles, so they wait in memory until it is sent.
    private static readonly TimeSpan _openFormLifetime = TimeSpan.FromHours(2);

    [SlashCommand("announce", "Writes an announcement with a form")]
    public Task AnnounceAsync(
        [Summary("channel", "Where to post it, otherwise in the current channel")]
        [ChannelTypes(ChannelType.Text, ChannelType.News)]
        IGuildChannel? channel = null,
        [Summary("roles", "Roles to notify, for example: @Members @Events")]
        string? roles = null) =>
        RoleMentions.Parse(roles, Context.Interaction.GuildId ?? 0) is { } roleIds
            ? OpenFormAsync(
                channel?.Id ?? Context.Interaction.ChannelId ?? 0,
                FormDrafts.CreateId(),
                new AnnouncementInput { RoleIds = roleIds })
            : ReplyWithErrorAsync(new Error(ErrorCodes.InvalidRoleMentions));

    [ComponentInteraction(EditId + "*:*")]
    public Task EditAgainAsync(ulong channelId, string draftId) =>
        drafts.Find<AnnouncementInput>(Context.User.Id, draftId) is { } input
            ? OpenFormAsync(channelId, draftId, input)
            : ReplyWithErrorAsync(FormDrafts.Expired);

    [ModalInteraction(FormId + "*:*:*")]
    public async Task SendAsync(ulong channelId, string draftId, int roleCount, AnnouncementForm form)
    {
        await DeferAsync(ephemeral: true);

        // Kept before sending, so that the text is not even lost if something unexpected happens.
        var input = new AnnouncementInput(form.Heading, form.Description, form.Link, form.ThumbnailUrl, form.Color)
        {
            RoleIds = drafts.Find<AnnouncementInput>(Context.User.Id, draftId)?.RoleIds ?? [],
        };
        drafts.Save(Context.User.Id, draftId, input);

        // Never send without the chosen roles unnoticed, e.g. after a restart of the bot.
        var sent = input.RoleIds.Count == roleCount
            ? await announcements.SendAsync(GetActor(), channelId, input)
            : new Error(AnnouncementErrors.RolesForgotten);
        if (!sent.Succeeded)
        {
            await ReplyWithFormErrorAsync(sent.Error, $"{EditId}{channelId}:{draftId}");
            return;
        }

        // The button of an earlier error message must not send the same text again.
        drafts.Remove<AnnouncementInput>(Context.User.Id, draftId);
        await ReplyPrivatelyAsync(texts["Sent", MentionUtils.MentionChannel(channelId), sent.Value.Url]);
    }

    private async Task OpenFormAsync(ulong channelId, string draftId, AnnouncementInput input)
    {
        // Checked early, so that nobody writes a text that cannot be posted.
        var access = await announcements.CheckAccessAsync(GetActor(), channelId, input.RoleIds);
        if (!access.Succeeded)
        {
            await ReplyWithErrorAsync(access.Error);
            return;
        }

        drafts.Save(Context.User.Id, draftId, input, _openFormLifetime);
        await RespondWithModalAsync(new ModalBuilder(
                texts["Form.Title"], $"{FormId}{channelId}:{draftId}:{input.RoleIds.Count}")
            .AddTextInput(texts["Title"], "title",
                maxLength: AnnouncementInput.MaxTitleLength, required: true, value: input.Title)
            .AddTextInput(texts["Description"], "description", TextInputStyle.Paragraph,
                maxLength: AnnouncementInput.MaxDescriptionLength, required: true, value: input.Description)
            .AddTextInput(texts["Link"], "link", placeholder: "https://",
                maxLength: AnnouncementInput.MaxLinkLength, required: false, value: input.Link)
            .AddTextInput(texts["Thumbnail"], "thumbnail", placeholder: "https://",
                maxLength: AnnouncementInput.MaxLinkLength, required: false, value: input.ThumbnailUrl)
            .AddTextInput(texts["Color"], "color", placeholder: "#5865F2",
                maxLength: 7, required: false, value: input.Color)
            .Build());
    }
}
