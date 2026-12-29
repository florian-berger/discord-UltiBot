namespace DiscordBot.Host.Dashboard;

/// <summary>Lets pages tell the navigation of the same browser tab that something has changed.</summary>
public sealed class DashboardState
{
    public event Action? Changed;

    public void NotifyChanged() => Changed?.Invoke();
}
