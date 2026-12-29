Post announcements as neatly formatted messages, called embeds. Your name and picture on this server appear as the author.

## On the website

1. Open your server in the dashboard and select **Announcements**.
2. Choose a channel and write a title and a text. The preview shows roughly what the message will look like in Discord.
3. Click **Send** and confirm.

Below the form, you can see earlier announcements with a link to each message. Announcements in channels you cannot see are left out. Entries are deleted after {{announcements_retention_days}} days; the messages in Discord stay.

## In Discord

`/announce` opens a form with the same fields. Without a channel, the announcement is posted in the current one. If something is wrong with your input, **Edit again** opens the form with your text for up to 15 minutes.

## Fields

| Field | Rules |
|---|---|
| Roles | Optional, up to 10. Only these roles are notified |
| Title | Up to 256 characters |
| Text | Up to 4,000 characters. Discord formatting such as `**bold**` and lists works |
| Link | Optional. Makes the title clickable |
| Thumbnail URL | Optional address of an image, starting with `https://`. It is shown small at the top right |
| Color | Optional color of the bar on the left, such as `#5865F2` |

## Good to know

- You can only post in channels in which you can write yourself.
- Mentions in the text do not notify anyone. To notify roles, choose them on the website, or in Discord with the `roles` parameter: `/announce roles: @Members @Events`. They are mentioned above the announcement.
- You can only choose roles that you can mention in the channel yourself. For `@everyone` and roles that not everyone may mention, both you and the bot need the permission *Mention @everyone, @here, and All Roles*.
- The bot adds a time to image addresses, so that Discord does not show an outdated image. A few servers reject this; you can tell because the image is missing in the preview.
