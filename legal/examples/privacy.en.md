# Privacy policy

> Template. It describes what the software does by default. Replace everything in square brackets, remove what does not apply and have the text checked.

## Responsible

[Name, address and email address]

## Which data is processed

| Data | Purpose | Deleted |
|---|---|---|
| Login: Discord user ID, name, address of the profile picture, encrypted Discord access tokens | Using the dashboard | After {{session_days}} days without use, or when logging out |
| Your Discord servers, and your name, roles and permissions there | Showing the servers you can manage, and checking what you may do | Kept in memory for about one minute, not stored |
| Audit log: user ID, name, action, affected channel and details, and time of changes | Traceability for server administrators | After {{audit_log_retention_days}} days |
| Raffles: content, user ID of whoever created them, user IDs and display names of participants and winners, and the times of entering and drawing | Running the raffle | {{raffles_retention_days}} days after the end. Until the end, you can withdraw your entry yourself |
| Announcements: content, user ID and name of the author, and time | History for server administrators and authorized roles | After {{announcements_retention_days}} days |
| Texts you enter in a form of the bot in Discord | Opening the form again after an error | Kept in memory for at most two hours |
| Settings of a server: its name and icon, language, time zone, modules, permissions, feeds and streamers, and the user IDs of whoever added or changed them | Functions of the bot | When they are removed, or together with the server (see below) |
| Entries of the feeds: title, summary, link, image address and name of the author, as published in the feed | Posting new entries in Discord | About 90 days after they have disappeared from the feed, or when no server uses the feed any more |
| Observed Twitch streamers: public ID, name, address of the profile picture, and the times of their last stream | Notifications about streams | When no server observes the streamer any more |

If the bot is removed from a server, all data of this server is deleted after {{left_guild_retention_days}} days, or immediately if an administrator chooses this. Expired data is deleted once a day.

Messages that the bot has posted in Discord are stored by Discord and stay there, for example announcements and the names of winners. The administrators of the server can delete them.

The bot does not read messages on your server. It only receives the commands, forms and buttons that you use.

## Who can see the data

- **Everyone who can see the channel in Discord:** what the bot posts there, for example the author of an announcement and the winners of a raffle.
- **Administrators of a server and roles they have authorized:** the data of the functions they may use, for example the participants of a raffle.
- **Only administrators of a server:** the audit log.
- **The operator of this bot:** all stored data.

[Legal basis, for example Art. 6(1)(b) and (f) GDPR]

## Cookies

Only cookies needed for functions of this website are used. There is no analytics and no advertising.

| Cookie | Purpose | Duration |
|---|---|---|
| `session` | Login | {{session_days}} days, extended with every use |
| `.AspNetCore.Correlation...` | Protects the login against forged requests | Until you are logged in, at most 15 minutes |
| `.AspNetCore.Antiforgery...` | Protects forms against forged requests | Until the browser is closed |
| `.AspNetCore.Culture` | Selected language | One year |
| `theme` | Selected color mode | One year |

## Other services

- **Discord:** the login and all functions of the bot use Discord. When you visit this website, your browser also loads profile pictures and server icons from Discord, which transmits your IP address to Discord. See the [privacy policy of Discord](https://discord.com/privacy). [Add details about the transfer to countries outside of the EU, if required]
- **Images:** previews in the dashboard load images directly from the addresses entered by users. The operators of these servers receive your IP address.
- **Twitch:** the bot asks Twitch whether the streamers entered on the servers are live. No data of visitors or Discord users is transmitted. [Remove if not used]
- **Feeds:** the bot loads the feeds entered on the servers. No data of visitors or Discord users is transmitted.

## Hosting

The software itself does not store IP addresses.

[Name and address of the hosting provider. Which data does it process, for example IP addresses in server logs, and for how long? Are there backups, and when are they deleted?]

## Your rights

You can request access to your data, its correction or its deletion. Contact: [email address]

[Further required information, for example the right to complain to a supervisory authority]
