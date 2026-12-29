using DiscordBot.Modules.Rss.Data;
using DiscordBot.Modules.Rss.Fetching;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DiscordBot.Modules.Rss;

/// <summary>Saves the results of fetching. Works on a feed locked by the caller's transaction.</summary>
public sealed class FeedStore(IOptions<RssOptions> options, TimeProvider time)
{
    private static readonly TimeSpan _maxDelay = TimeSpan.FromDays(1);

    private TimeSpan Interval => TimeSpan.FromMinutes(options.Value.PollIntervalMinutes);

    /// <summary>
    /// Until the end of the transaction, nobody else can add entries. This way, the IDs of a feed's entries become
    /// visible in ascending order and no entry can be skipped.
    /// </summary>
    /// <returns>Null if the feed no longer exists.</returns>
    public static async Task<Feed?> LockAsync(RssDbContext context, string url, CancellationToken cancellationToken) =>
        (await context.Feeds
            .FromSql($"SELECT * FROM rss.feeds WHERE url = {url} FOR UPDATE")
            .ToListAsync(cancellationToken)).SingleOrDefault();

    public Task CreateIfMissingAsync(RssDbContext context, string url, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlAsync(
            $"INSERT INTO rss.feeds (url, next_poll_at, failure_count) VALUES ({url}, {time.GetUtcNow()}, 0) ON CONFLICT (url) DO NOTHING",
            cancellationToken);

    /// <summary>Saves new entries, or the error with a growing delay.</summary>
    public async Task ApplyAsync(RssDbContext context, Feed feed, FetchResult result, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        feed.LastError = result.Error?.Code;
        feed.LastErrorStatus = result.Error?.Args.OfType<int>().Cast<int?>().FirstOrDefault();
        if (result.Error is not null)
        {
            feed.FailureCount++;
            var delay = Interval * Math.Pow(2, Math.Min(feed.FailureCount - 1, 10));
            delay = result.RetryAfter > delay ? result.RetryAfter.Value : delay;
            feed.NextPollAt = now + (delay < _maxDelay ? delay : _maxDelay);
            await context.SaveChangesAsync(cancellationToken);
            return;
        }

        feed.FailureCount = 0;
        feed.NextPollAt = now + Interval;
        if (result.Feed is { } content)
        {
            feed.Title = content.Title;
            feed.SiteUrl = content.SiteUrl;
            feed.ETag = result.ETag;
            feed.LastModified = result.LastModified;
            feed.LastContentAt = now;
            await SaveEntriesAsync(context, feed.Id, content.Entries, now, cancellationToken);
        }

        await context.SaveChangesAsync(cancellationToken);

        // Everything up to here was published while these subscriptions were not active.
        var newest = await GetNewestItemIdAsync(context, feed.Id, cancellationToken);
        await context.Subscriptions
            .Where(subscription => subscription.FeedId == feed.Id && subscription.LastItemId == null)
            .ExecuteUpdateAsync(
                update => update.SetProperty(subscription => subscription.LastItemId, newest), cancellationToken);
    }

    public static async Task<long> GetNewestItemIdAsync(
        RssDbContext context, long feedId, CancellationToken cancellationToken) =>
        await context.FeedItems
            .Where(item => item.FeedId == feedId)
            .MaxAsync(item => (long?)item.Id, cancellationToken) ?? 0;

    private static async Task SaveEntriesAsync(
        RssDbContext context, long feedId, IReadOnlyList<ParsedEntry> entries, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var keys = entries.Select(entry => entry.Key).ToList();
        var known = context.FeedItems.Where(item => item.FeedId == feedId && keys.Contains(item.ItemKey));
        var knownKeys = await known.Select(item => item.ItemKey).ToHashSetAsync(cancellationToken);
        await known.ExecuteUpdateAsync(update => update.SetProperty(item => item.LastSeenAt, now), cancellationToken);

        // Many feeds only contain the newest entries, e.g. 15 videos on YouTube. If one of them is deleted, an older one
        // moves up that was never seen before, but is not new.
        var oldest = await context.FeedItems
            .Where(item => item.FeedId == feedId)
            .MinAsync(item => item.PublishedAt, cancellationToken);

        // The database assigns ascending IDs in this order.
        context.FeedItems.AddRange(entries.Where(IsNew).Select(entry => new FeedItem
        {
            FeedId = feedId,
            ItemKey = entry.Key,
            Title = entry.Title,
            Link = entry.Link,
            Summary = entry.Summary,
            ImageUrl = entry.ImageUrl,
            Author = entry.Author,
            PublishedAt = entry.PublishedAt,
            LastSeenAt = now,
        }));

        // Without dates, the comparisons are false.
        bool IsNew(ParsedEntry entry) => !knownKeys.Contains(entry.Key) && !(entry.PublishedAt < oldest);
    }
}
