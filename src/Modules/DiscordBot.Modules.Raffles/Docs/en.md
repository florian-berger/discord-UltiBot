Members enter a raffle with a button. At the end, the bot draws the winners and announces them.

## Creating a raffle

On the website, open your server in the dashboard, select **Raffles** and click **New raffle**. In Discord, `/raffle create` opens a form with the same fields. Without a channel, the raffle is posted in the current one.

| Field | Rules |
|---|---|
| Name | Up to 256 characters |
| Description | Up to 4,000 characters. Formatting of Discord such as `**bold**` works |
| Number of winners | 1 to 50 |
| End | One minute to one year in the future, in the time zone of the server |
| Image URL | Optional address of an image, starting with `https://` |

In Discord, the end can be a duration or a date:

- `30m`, `12h`, `3d 12h`, `2w`
- `2027-01-31 20:00` or `31.01.2027 20:00`

A server can have up to {{raffles_max_active_per_guild}} running raffles.

## Taking part

Everyone who sees the message can click **Enter**, without any permission for the bot. Each member has one entry. Clicking again offers to leave the raffle. The number of entries in the message is updated about once a minute.

The page of a raffle on the website lists all participants. Members who can use this module see their names and when they entered.

## Drawing the winners

- The winners are drawn automatically within about two minutes after the end. Entering is no longer possible as soon as the end is reached.
- Every entry has the same chance. Members who have left the server are skipped.
- The winners are mentioned and notified in a reply to the raffle. If there are fewer entries than winners, everyone wins.

Raffles can be managed on the website or with these commands:

- `/raffle end` draws immediately.
- `/raffle cancel` ends a raffle without winners.
- `/raffle reroll` draws someone else instead of a winner. If there are several winners, choose with `user` who to replace. Nobody can win the same raffle twice.

## Good to know

- If the module is turned off, nobody can enter and nothing is drawn. Raffles that have ended in the meantime are drawn as soon as it is turned on again.
- If the bot cannot write in the channel at the end, the winners are kept and shown on the website. It tries to announce them every hour, for one day.
- Raffles in channels you cannot see are not listed.
- Finished raffles are deleted after {{raffles_retention_days}} days. After that, no one else can be drawn.
