using System.Text.Json;
using DiscordBot.Abstractions.Guilds;
using DiscordBot.Abstractions.Localization;
using DiscordBot.Core.Data;
using DiscordBot.Core.Localization;
using DiscordBot.Host.Resources;
using Microsoft.Extensions.Localization;

namespace DiscordBot.Host.Content;

/// <summary>Turns codes and IDs of the audit log into texts for the person who is looking at it.</summary>
public sealed class AuditFormatter(
    IStringLocalizer<WebTexts> texts, ModuleTexts modules, IGuildDirectory guilds)
{
    /// <summary>Modules provide the texts of their own actions under the same key.</summary>
    public string Action(string action) =>
        texts[$"Audit.{action}"] is { ResourceNotFound: false } text ? text.Value
        : modules.Find($"Audit.{action}") ?? action;

    public IEnumerable<string> Details(AuditLogEntry entry, Actor reader)
    {
        if (entry.Details is null)
        {
            yield break;
        }

        using var details = JsonDocument.Parse(entry.Details);
        foreach (var property in details.RootElement.EnumerateObject())
        {
            var value = property.Name switch
            {
                "module" => modules.Name(property.Value.GetString() ?? ""),
                "added" or "removed" or "notified" => string.Join(", ", property.Value.EnumerateArray().Select(RoleName)),
                "channel" => ChannelName(property.Value.GetString()),
                // The title of a post would reveal what a hidden channel is about.
                "title" => FindChannel(details.RootElement) is null ? null : property.Value.GetString(),
                "language" => SupportedLanguages.Find(property.Value.GetString())?.NativeName,
                _ => property.Value.ToString(),
            };
            if (!string.IsNullOrEmpty(value))
            {
                var label = texts[$"Audit.Detail.{property.Name}"];
                yield return label.ResourceNotFound ? value : $"{label.Value}: {value}";
            }
        }

        string RoleName(JsonElement id) =>
            id.GetString() == reader.GuildId.ToString() ? "@everyone"
            : guilds.GetRoles(reader.GuildId).FirstOrDefault(role => role.Id.ToString() == id.GetString())?.Name
                ?? texts["Role.Deleted"].Value;

        // A channel the reader cannot see must not be revealed.
        string ChannelName(string? id) =>
            FindVisibleChannel(id) is { } channel ? $"#{channel.Name}" : texts["Channel.Hidden"].Value;

        ChannelInfo? FindChannel(JsonElement all) =>
            all.TryGetProperty("channel", out var channel) ? FindVisibleChannel(channel.GetString()) : null;

        ChannelInfo? FindVisibleChannel(string? id) =>
            ulong.TryParse(id, out var channelId) ? guilds.FindVisibleChannel(reader, channelId) : null;
    }
}
