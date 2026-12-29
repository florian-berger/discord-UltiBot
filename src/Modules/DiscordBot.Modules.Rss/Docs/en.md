Posts new entries of RSS and Atom feeds in a channel of your choice, for example from blogs, news sites, podcasts or YouTube channels.

## On the website

1. Open your server in the dashboard and select **RSS reader**.
2. Click **Add feed**, enter the address of the feed and choose a channel. If you like, also choose roles to notify.
3. The bot reads the feed immediately. If something is wrong with the address, you see it right away.

Existing entries are not posted, only new ones from then on. With **Send latest entry as test**, you can see what the messages look like.

## In Discord

`/rss add` adds a feed, `/rss list` shows all feeds and `/rss remove` removes one. Without a channel, new entries are posted in the current one.

## Notifying roles

Up to 10 roles can be notified about every new entry. Choose them on the website, or in Discord with the `roles` parameter: `/rss add url: … roles: @Members @Events`. They are mentioned above the entry.

- You can only choose roles that you can mention in the channel yourself. For `@everyone` and roles that not everyone may mention, both you and the bot need the permission *Mention @everyone, @here, and All Roles*.
- If several entries are new, each of them notifies the roles.
- **Send latest entry as test** shows the mentions but notifies nobody.

## YouTube channels

YouTube offers a feed for every channel: `https://www.youtube.com/feeds/videos.xml?channel_id=UC…`

The ID starting with `UC` is on the page of the channel: open the description, then click **Share channel** and **Copy channel ID**.

## How it works

- Each feed is checked about every {{rss_poll_interval_minutes}} minutes.
- If there are many new entries at once, they are posted in small groups, oldest first.
- Entries that are published while a feed is paused or the module is turned off are not posted later.
- A server can have up to {{rss_max_feeds_per_guild}} feeds. The same feed can be posted in several channels.

## If something does not work

The list shows the last error of each feed.

- **The feed cannot be read:** the bot keeps trying, with longer and longer breaks of up to one day.
- **The bot cannot post in the channel:** it tries again several times within a few hours. After five failures, the feed is paused. Correct the permissions or choose another channel, then click **Resume**.
- **Not a feed:** you need the address of the feed itself, not of the website. It often ends with `/feed`, `/rss` or `.xml`.

## Good to know

- You can only choose channels in which you can write yourself. Feeds in channels you cannot see are listed without the name of the channel.
- Mentions in the text of entries never notify anyone.
- Addresses with a user name and password are not possible. Everyone who may use this module can see the address of a feed, so do not add private feeds that others should not read.
