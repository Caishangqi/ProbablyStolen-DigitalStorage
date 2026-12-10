namespace ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

/// <summary>Controls when an ordinary dock refresh may replace input controls.</summary>
public static class DockRefreshPolicy
{
    /// <summary>Ordinary refresh waits for release. Page publication always draws its own dock.</summary>
    public static bool CanRefresh(bool buttonHeld) => !buttonHeld;
}
