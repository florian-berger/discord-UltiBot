# Security

## Reporting a vulnerability

Please report vulnerabilities privately on GitHub, not in a public issue, discussion or pull request:

1. Open the **Security** tab of this repository.
2. Choose **Report a vulnerability** and fill in the form.

Only you and the maintainers can see the report. You can discuss the problem there, and you will be told when it is fixed. The vulnerability is published together with the fix, and you are named in it if you like.

Helpful information:

- the version, shown at the bottom of every page of the website
- what an attacker can do, and what they need for it, for example a login or a certain role
- the steps to reproduce it

Never include real tokens, the content of your `.env` or data of other people. Please only test with your own installation and your own Discord server.

## Supported versions

Only the latest release receives security fixes. How to update is described in the [README](README.md#updates).

## What does not belong here

- **Vulnerabilities in Discord, Twitch or PostgreSQL:** report them to the respective project or company.
- **Vulnerabilities in a library used by the bot:** report them to the library. If the bot can be attacked through it, please report that here as well.
- **Problems with somebody else's bot:** contact whoever runs it. Every installation is run independently.

## If your own secrets became public

Replace them right away, even if you have already deleted the message or file:

- **Bot token and client secret:** reset them in the [Discord Developer Portal](https://discord.com/developers/applications).
- **Twitch client secret:** create a new one in the [Twitch Developer Console](https://dev.twitch.tv/console/apps).

Enter the new values in `.env` and run `docker compose up -d` again.
