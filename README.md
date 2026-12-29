# Discord Bot

![GitHub License](https://img.shields.io/github/license/florian-berger/discord-UltiBot?style=for-the-badge)
![GitHub branch check runs](https://img.shields.io/github/check-runs/florian-berger/discord-UltiBot/main?nameFilter=test&style=for-the-badge&label=Tests)
[![Issues](https://img.shields.io/github/issues/florian-berger/discord-UltiBot?style=for-the-badge)](https://github.com/florian-berger/discord-UltiBot/issues)
[![Discord](https://img.shields.io/discord/302523634075828226?label=My%20Discord&logo=discord&style=for-the-badge)](https://ultgmng.de/discord)

A self-hostable, modular Discord bot with a web dashboard.

- **Announcements:** formatted messages with a preview, written on the website or in Discord
- **RSS reader:** posts new entries of RSS and Atom feeds, including YouTube channels
- **Raffles:** with a button for entering, automatic draw and redraws
- **Twitch:** notifies when streamers go live

Every module can be turned on for each server, and administrators choose which roles may use it. Everything works on the website and with slash commands, in English and German.

> **In development.** There is no release yet, and no image has been published. Until then, use the command under [Development](#development).

## Self-hosting

You need Docker with Compose 2.24 or newer. The source code is not necessary.

### Setup

1. Create an application in the [Discord Developer Portal](https://discord.com/developers/applications) and note three values:
   - *OAuth2*: **Client ID** and **Client Secret**
   - *Bot > Reset Token*: the **token**. The *Public Key* is not needed, and all *Privileged Gateway Intents* can stay off
2. Under *OAuth2 > Redirects*, add these two addresses. For a public website, replace `http://localhost:8080` with your own address:
   - `http://localhost:8080/signin-discord`
   - `http://localhost:8080/install/callback`
3. Download [compose.yaml](compose.yaml) and [.env.example](.env.example) into an empty folder. Rename `.env.example` to `.env`.
4. Fill in the required values at the top of `.env`. Create the two secrets with these commands. `openssl` is included in Linux, macOS and Git for Windows:

   ```shell
   openssl rand -base64 32    # ENCRYPTION_KEY
   openssl rand -hex 24       # POSTGRES_PASSWORD
   ```
5. Start the bot:

   ```shell
   docker compose up -d
   ```
6. Open <http://localhost:8080>, log in and add the bot to your server.

All other settings are optional and explained in `.env`. After a change, run `docker compose up -d` again.

### Who can add the bot

By default, everyone who knows your bot can add it to their own servers. If it is only meant for you:

1. In the [Discord Developer Portal](https://discord.com/developers/applications), set *Installation > Install Link* to *None*. Otherwise, Discord does not allow the next step.
2. Turn off *Bot > Public Bot*. From then on, only the owner of the application can add the bot.
3. When the bot is on all your servers, also set `ALLOW_NEW_GUILDS=false` in `.env` and run `docker compose up -d` again. The bot then leaves every new server immediately.

### Public website with HTTPS

If others should use the website, it needs HTTPS. A reverse proxy such as nginx proxy manager, Caddy or Traefik provides it. The proxy must support WebSockets.

1. Set your address in `.env`:

   ```shell
   PUBLIC_BASE_URL=https://bot.example.com
   ```
2. Add the redirects for this address in the Discord Developer Portal, as in step 2 of the setup.
3. Set up the proxy (see below) and run `docker compose up -d` again.
4. Add a [legal notice and a privacy policy](#legal-notice-and-privacy-policy).

**Example for nginx proxy manager**, under *Hosts > Proxy Hosts > Add Proxy Host*:

| Tab | Setting | Value |
|---|---|---|
| Details | Domain Names | `bot.example.com` |
| Details | Scheme | `http` |
| Details | Forward Hostname / IP | `discord-bot` |
| Details | Forward Port | `8080` |
| Details | Cache Assets | Off |
| Details | Websockets Support | **On**, otherwise the dashboard does not work |
| SSL | SSL Certificate | Request a new certificate |
| SSL | Force SSL, HTTP/2 Support | On |

The name `discord-bot` works if nginx proxy manager runs in Docker on the same machine and both share a network. Create the file `compose.override.yaml` next to `compose.yaml`. Compose loads it automatically:

```yaml
services:
  app:
    ports: !reset []
    networks:
      default:
      proxy:
        aliases:
          - discord-bot

networks:
  proxy:
    external: true
    name: npm_default # network of nginx proxy manager, see "docker network ls"
```

**Keep port 8080 closed.** By default, the website can also be reached directly on port 8080, without HTTPS and past the proxy. Docker opens the port even if a firewall such as `ufw` blocks it. The file above closes it. Without a shared network:

- **The proxy runs on the same machine, but not in Docker:** set `HTTP_PORT=127.0.0.1:8080` in `.env` and forward to `127.0.0.1`.
- **The proxy runs on another machine:** forward to the IP address of the Docker host, and only allow the proxy to reach the port, for example in the firewall of your router or provider.

### Legal notice and privacy policy

If your website is public, copy the templates from [legal/examples](legal/examples) into the `legal` folder next to `compose.yaml`. Complete them, remove the note at the top and have them checked. The footer links to them as soon as they exist; no restart is needed.

Also enter the address of the privacy policy, for example `https://bot.example.com/privacy`, in the Discord Developer Portal under *General Information*.

### Name and image of the website

The website uses the name and picture of your bot in Discord. You can use your own instead. The image then also becomes the icon in the browser tab, where a square one looks best.

1. Put the image into the `branding` folder next to `compose.yaml`. PNG, JPG, WebP, GIF and SVG are possible.
2. Set both values in `.env`. One of them alone is possible as well:

   ```shell
   WEBSITE_NAME="My website"
   WEBSITE_IMAGE=logo.png
   ```
3. Run `docker compose up -d` again. If you replace the image later under the same name, no restart is needed.

`WEBSITE_IMAGE` can also be an address starting with `https://`. Visitors then load the image from that server, which receives their IP address.

### Admin dashboard

As the operator, you can open a page with numbers about the whole installation: servers, logins, feeds, raffles, streamers and the database. It shows no names of servers, and it gives you no additional permissions on them.

1. In Discord, turn on *Settings > Advanced > Developer Mode*. Then right-click your name and choose *Copy User ID*.
2. Enter the ID in `.env` as `SUPER_USER_IDS`. Separate several IDs with commas.
3. Run `docker compose up -d` again. The link to the page is at the top of the dashboard, next to the server selection.

### Twitch notifications

The Twitch module is only available with your own Twitch application:

1. Turn on two-factor authentication for your Twitch account.
2. Register an application in the [Twitch Developer Console](https://dev.twitch.tv/console/apps). Twitch requires an *OAuth Redirect URL*, but the bot does not use it, so enter `http://localhost`. As *Client Type*, choose *Confidential*.
3. Enter the client ID and a new client secret as `TWITCH_CLIENT_ID` and `TWITCH_CLIENT_SECRET` in `.env` and run `docker compose up -d` again.
4. Turn on the module on the website.

### Updates

Create a [backup](#backup) first, because the database is updated automatically at the start and cannot be changed back.

```shell
docker compose pull
docker compose up -d
```

### Backup

You need three things:

- **The database.** These commands save it as `backup.sql`:

  ```shell
  docker compose exec db pg_dump -U discordbot -f /tmp/backup.sql discordbot
  docker compose cp db:/tmp/backup.sql backup.sql
  ```
- **`.env`.** Keep it in a different place than the database. Together, they would reveal the Discord tokens of the logged-in users.
- **The folders `legal` and `branding`** and `compose.override.yaml`, if you use them.

To restore the database, for example on a new machine, put `backup.sql` next to `compose.yaml`. **This replaces all current data:**

```shell
docker compose stop app
docker compose up -d --wait db
docker compose cp backup.sql db:/tmp/backup.sql
docker compose exec db dropdb -U discordbot --if-exists --force discordbot
docker compose exec db createdb -U discordbot discordbot
docker compose exec db psql -U discordbot -d discordbot -v ON_ERROR_STOP=1 -q -f /tmp/backup.sql
docker compose up -d
```

If you have changed `POSTGRES_USER` or `POSTGRES_DB`, use those names instead of `discordbot`.

If only `ENCRYPTION_KEY` is lost, create a new one. All users then have to log in again, but nothing else is lost.

### Stored data

Everything is in the PostgreSQL database, in the Docker volume `discord-bot_db-data`:

| Data | Deleted |
|---|---|
| Settings of the servers, feeds, streamers | When removed, or 30 days after the bot has left the server. Administrators can also delete everything immediately |
| Audit log, with user IDs and names | After 180 days (`AUDIT_LOG_RETENTION_DAYS`) |
| Raffles, with user IDs and names of the participants | 90 days after the end (`RAFFLES_RETENTION_DAYS`) |
| History of announcements | After 365 days (`ANNOUNCEMENTS_RETENTION_DAYS`) |
| Logins, with encrypted Discord tokens | After 7 days without use, or when logging out |

The bot does not read or store messages. The [template of the privacy policy](legal/examples/privacy.en.md) describes the data in detail.

### If something does not work

- `docker compose ps` shows whether both containers are running, and `docker compose logs app` why the app does not start. It names every wrong setting.
- <http://localhost:8080/health/ready> shows `Healthy` when the app, the database and the connection to Discord are working.
- **"Invalid OAuth2 redirect_uri" when logging in:** the redirects in the Discord Developer Portal must match `PUBLIC_BASE_URL` exactly.
- **The dashboard opens, but does not react:** the proxy does not forward WebSockets.
- **The database rejects the password:** `POSTGRES_PASSWORD` only applies when the database is created. Changing it later has no effect on an existing database.

## Development

| File | Purpose |
|---|---|
| `compose.yaml` | Runs the published image. This is all self-hosters need |
| `compose.dev.yaml` | Additions for development: builds the image from the source code and makes the database reachable at `localhost:5432` |

Build and start everything in Docker (needs a filled-in `.env`):

```shell
docker compose -f compose.yaml -f compose.dev.yaml up -d --build
```

Or run only the database in Docker and the app directly. This requires the .NET SDK 10 or newer and the .NET 10 ASP.NET Core runtime:

```shell
docker compose -f compose.yaml -f compose.dev.yaml up -d db
dotnet run --project src/DiscordBot.Host
```

Build and test:

```shell
dotnet build DiscordBot.slnx
dotnet test --solution DiscordBot.slnx    # the integration tests need Docker
```

When the app runs outside of Docker, its settings come from .NET user secrets instead of `.env`:

```shell
cd src/DiscordBot.Host
dotnet user-secrets set "Discord:Token" "..."
dotnet user-secrets set "Discord:ClientId" "..."
dotnet user-secrets set "Discord:ClientSecret" "..."
dotnet user-secrets set "Bot:EncryptionKey" "..."
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Database=discordbot;Username=discordbot;Password=..."
```

### Database changes

```shell
dotnet tool restore
dotnet ef migrations add NAME --project src/DiscordBot.Core --startup-project src/DiscordBot.Host --output-dir Data/Migrations
```

## Contributing

How to contribute, write a module or add a language is described in [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[AGPL-3.0](LICENSE). If you run a modified version for others, you must offer them its source code.
