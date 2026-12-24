namespace ProbablyStolen.DigitalStorage.Platform.Events;

/// <summary>
/// Signals that a native write changed how much of a liquid an item holds, or its capacity. One pour raises it once
/// per liquid it changed. Subscribers must defer transfers until the surrounding native operation has finished.
/// </summary>
internal readonly struct FluidContentsChanged
{
    internal FluidContentsChanged(GameItem item) => Item = item;

    internal GameItem Item { get; }
}
