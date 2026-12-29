# Compiles on the build machine's own architecture; the result runs on amd64 and arm64.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
ARG VERSION=0.1.0-local
WORKDIR /src

# Restore separately, so that packages are only downloaded again when dependencies change.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/DiscordBot.Abstractions/*.csproj src/DiscordBot.Abstractions/
COPY src/DiscordBot.Core/*.csproj src/DiscordBot.Core/
COPY src/DiscordBot.Gateway/*.csproj src/DiscordBot.Gateway/
COPY src/DiscordBot.Host/*.csproj src/DiscordBot.Host/
COPY src/DiscordBot.Web.Shared/*.csproj src/DiscordBot.Web.Shared/
COPY src/Modules/DiscordBot.Modules.Announcements/*.csproj src/Modules/DiscordBot.Modules.Announcements/
COPY src/Modules/DiscordBot.Modules.Raffles/*.csproj src/Modules/DiscordBot.Modules.Raffles/
COPY src/Modules/DiscordBot.Modules.Rss/*.csproj src/Modules/DiscordBot.Modules.Rss/
COPY src/Modules/DiscordBot.Modules.Twitch/*.csproj src/Modules/DiscordBot.Modules.Twitch/
RUN dotnet restore src/DiscordBot.Host

COPY . .
RUN dotnet publish src/DiscordBot.Host -c Release -o /app --no-restore -p:Version=$VERSION -p:UseAppHost=false
# The dashboard does not work without this script, and nothing else would report that it is missing.
RUN test -f /app/wwwroot/_framework/blazor.web.js

# No shell and no root user. "extra" contains the time zone and language data.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra
WORKDIR /app
COPY --from=build /app .
EXPOSE 8080
ENTRYPOINT ["dotnet", "DiscordBot.Host.dll"]
