using DiscordBot.Host.Dashboard;

namespace DiscordBot.UnitTests;

public sealed class DashboardAddressTests
{
    [Theory]
    [InlineData("dashboard/100", 100UL)]
    [InlineData("dashboard/100/settings", 100UL)]
    [InlineData("dashboard/100?x=1", 100UL)]
    [InlineData("dashboard", null)]
    [InlineData("dashboard/added/100", null)]
    [InlineData("dashboard/100abc", null)]
    [InlineData("docs/100", null)]
    public void Finds_the_server_of_an_address(string path, ulong? expected) =>
        Assert.Equal(expected, DashboardAddress.FindGuildId(path));
}
