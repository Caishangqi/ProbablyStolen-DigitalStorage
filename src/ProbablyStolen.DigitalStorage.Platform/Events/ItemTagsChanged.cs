namespace ProbablyStolen.DigitalStorage.Platform.Events;

/// <summary>
/// Signals a native tag write that may affect an item's identity. Subscribers must defer transfers until the
/// surrounding native operation has finished.
/// </summary>
internal readonly struct ItemTagsChanged
{
    internal ItemTagsChanged(GameItem item) => Item = item;

    internal GameItem Item { get; }
}
