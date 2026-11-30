namespace ProbablyStolen.DigitalStorage.Client.Ui.Animation;

internal static class Easing
{
    internal static float OutQuadratic(float progress)
    {
        var remaining = 1f - progress;
        return 1f - remaining * remaining;
    }
}
