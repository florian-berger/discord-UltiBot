using System.Globalization;
using DiscordBot.Abstractions.Auditing;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Messaging;
using DiscordBot.Abstractions.Modules;
using DiscordBot.Abstractions.Results;
using DiscordBot.Modules.Announcements.Data;
using Microsoft.EntityFrameworkCore;

namespace DiscordBot.Modules.Announcements;

public sealed record SentAnnouncement(ulong GuildId, ulong ChannelId, ulong MessageId)
{
    public string Url => string.Create(
        CultureInfo.InvariantCulture, $"https://discord.com/channels/{GuildId}/{ChannelId}/{MessageId}");
}

public sealed record AnnouncementHistoryEntry(
    long Id, string Title, string AuthorName, string ChannelName, DateTimeOffset SentAt, string Url);

public sealed record AnnouncementHistory(IReadOnlyList<AnnouncementHistoryEntry> Entries, int PageCount);

public sealed class AnnouncementService(
    IDbContextFactory<AnnouncementsDbContext> contexts,
    IModuleAuthorizer authorizer,
    IGuildDirectory guilds,
    IDiscordPublisher publisher,
    IAuditLog auditLog,
    TimeProvider time)
{
    public const int PageSize = 10;

    /// <summary>May the actor post in this channel and notify these roles? Asked before a form is opened, and again when sending.</summary>
    public async Task<Result> CheckAccessAsync(
        Actor actor, ulong channelId, IReadOnlyCollection<ulong> roleIds, CancellationToken cancellationToken = default)
    {
        var authorization = await authorizer.AuthorizeModuleAsync(actor, AnnouncementsModule.Id, cancellationToken);
        if (!authorization.Succeeded)
        {
            return authorization;
        }

        var channel = guilds.CheckPostable(actor, channelId);
        return channel.Succeeded ? guilds.CheckMentionable(actor, channelId, roleIds) : channel.Error;
    }

    public async Task<Result<SentAnnouncement>> SendAsync(
        Actor actor, ulong channelId, AnnouncementInput input, CancellationToken cancellationToken = default)
    {
        var access = await CheckAccessAsync(actor, channelId, input.RoleIds, cancellationToken);
        if (!access.Succeeded)
        {
            return access.Error;
        }

        var validation = input.Validate();
        if (!validation.Succeeded)
        {
            return validation.Error;
        }

        var content = validation.Value;
        var announcement = new Announcement
        {
            GuildId = actor.GuildId,
            ChannelId = channelId,
            Title = content.Title,
            Description = content.Description,
            LinkUrl = content.Link,
            ThumbnailUrl = content.ThumbnailUrl,
            Color = (int?)content.Color,
            AuthorId = actor.UserId,
            AuthorName = actor.DisplayName,
            SentAt = time.GetUtcNow(),
        };

        // Saved first, so that a problem with the database cannot leave a message that is missing in the history.
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        context.Announcements.Add(announcement);
        await context.SaveChangesAsync(cancellationToken);

        var message = await publisher.SendAsync(
            actor.GuildId, channelId,
            new OutgoingMessage(content.ToEmbed(actor, announcement.SentAt)).WithRoleMentions(actor.GuildId, input.RoleIds),
            cancellationToken: cancellationToken);

        // From here on, nothing is cancelled, because the message may already be visible.
        if (!message.Succeeded)
        {
            context.Announcements.Remove(announcement);
            await context.SaveChangesAsync(CancellationToken.None);
            return message.Error;
        }

        announcement.MessageId = message.Value;
        await context.SaveChangesAsync(CancellationToken.None);
        await auditLog.RecordAsync(
            actor,
            "announcements.sent",
            new
            {
                channel = channelId.ToString(CultureInfo.InvariantCulture),
                title = content.Title,
                notified = input.RoleIds.Select(id => id.ToString(CultureInfo.InvariantCulture)),
            },
            CancellationToken.None);
        return new SentAnnouncement(actor.GuildId, channelId, message.Value);
    }

    /// <summary>Newest first. Leaves out announcements in channels that are hidden from the actor.</summary>
    /// <param name="page">Starts at 1.</param>
    public async Task<Result<AnnouncementHistory>> GetHistoryAsync(
        Actor actor, int page, CancellationToken cancellationToken = default)
    {
        var authorization = await authorizer.AuthorizeModuleAsync(actor, AnnouncementsModule.Id, cancellationToken);
        if (!authorization.Succeeded)
        {
            return authorization.Error;
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var sent = context.Announcements.AsNoTracking()
            .Where(announcement => announcement.GuildId == actor.GuildId && announcement.MessageId != null);

        var usedChannels = await sent
            .Select(announcement => announcement.ChannelId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var visible = usedChannels
            .Select(id => guilds.FindVisibleChannel(actor, id))
            .OfType<ChannelInfo>()
            .ToDictionary(channel => channel.Id, channel => channel.Name);
        var visibleIds = visible.Keys.ToList();
        sent = sent.Where(announcement => visibleIds.Contains(announcement.ChannelId));

        var count = await sent.CountAsync(cancellationToken);
        var items = await sent
            .OrderByDescending(announcement => announcement.SentAt).ThenByDescending(announcement => announcement.Id)
            .Skip((Math.Max(page, 1) - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync(cancellationToken);
        return new AnnouncementHistory(
            [.. items.Select(item => new AnnouncementHistoryEntry(
                item.Id, item.Title, item.AuthorName, visible[item.ChannelId], item.SentAt,
                new SentAnnouncement(item.GuildId, item.ChannelId, item.MessageId!.Value).Url))],
            (count + PageSize - 1) / PageSize);
    }
}
