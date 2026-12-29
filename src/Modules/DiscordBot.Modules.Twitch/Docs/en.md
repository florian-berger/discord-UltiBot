Posts a notification in a channel of your choice when a streamer goes live on Twitch.

## On the website

1. Open your server in the dashboard and select **Twitch**.
2. Click **Add streamer**, enter the name or the address of the Twitch channel and choose a channel in Discord.
3. If you like, also choose roles to notify and write your own text.

With **Send test notification**, you can see what the messages look like. Tests notify nobody.

## In Discord

`/twitch add` adds a streamer, `/twitch list` shows all of them and `/twitch remove` removes one. Without a channel, notifications are posted in the current one.

## The message

It shows the title of the stream, the category, a preview image and a button to watch. Above it is the text "… is now live on Twitch!" or your own text with up to 1,000 characters.

## Notifying roles

Up to 10 roles can be notified. Choose them on the website, or in Discord with the `roles` parameter: `/twitch add streamer: … roles: @Members @Events`.

- You can only choose roles that you can mention in the channel yourself. For `@everyone` and roles that not everyone may mention, both you and the bot need the permission *Mention @everyone, @here, and All Roles*.
- Mentions in your own text do not notify anyone. Use the roles for that.

## How it works

- Streamers are checked about every minute. Twitch itself also needs a moment to report a new stream, so the notification usually appears within a few minutes.
- There is one notification for each stream. If a stream is interrupted and continues within 10 minutes, there is no second one.
- If a streamer is already live when you add them, only the next stream is posted. The same applies after **Resume** and after turning on the module.
- If the bot was offline when a stream started, it posts the notification later, but only within the first hour of the stream.
- A server can have up to {{twitch_max_streamers_per_guild}} streamers. The same streamer can be posted in several channels.

## If something does not work

- **The bot cannot post in the channel:** the list shows the reason. The bot tries again every 10 minutes during the first hour of a stream. As soon as the permissions are correct, everything works again by itself.
- **A streamer is not found:** some streamers show their name in another script. Then use the name from the address of the channel.
- **Twitch is not reachable:** the page shows a note. The bot keeps trying every minute.

## Good to know

- You can only choose channels in which you can write yourself. Streamers in channels you cannot see are listed without the name of the channel.
- If a streamer changes their name on Twitch, the notifications continue.
