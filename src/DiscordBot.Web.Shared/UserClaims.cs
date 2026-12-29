using System.Globalization;
using System.Security.Claims;

namespace DiscordBot.Web.Shared;

public static class UserClaims
{
    public const string AvatarUrl = "avatar_url";

    /// <summary>The Discord ID, or null without a login.</summary>
    public static ulong? GetUserId(this ClaimsPrincipal user) =>
        ulong.TryParse(
            user.FindFirst(ClaimTypes.NameIdentifier)?.Value, NumberStyles.None, CultureInfo.InvariantCulture,
            out var id)
            ? id
            : null;
}
