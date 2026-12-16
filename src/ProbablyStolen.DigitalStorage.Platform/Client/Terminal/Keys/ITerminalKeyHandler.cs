using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Keys;

/// <summary>
/// How a storage view shows and moves the entries of one key type other than items. Items are the stored game items
/// themselves, so the view shows their native tooltip and takes them out by click and drag; every other key type
/// joins the view through a handler.
/// </summary>
internal interface ITerminalKeyHandler
{
    /// <summary>Gets the key type this handler serves.</summary>
    KeyType KeyType { get; }

    /// <summary>Gets the main tooltip of a hovered entry, or null to show none.</summary>
    RichText? Tooltip(TerminalEntry entry);

    /// <summary>
    /// Offered a primary press on a shown group of this key type; returns true to take the gesture from the item drag.
    /// </summary>
    bool TryPress(PointerGesture gesture, DisplayEntry group, float? nativeThreshold);

    /// <summary>Gets whether a gesture taken by <see cref="TryPress"/> is still going.</summary>
    bool OwnsGesture { get; }

    /// <summary>Continues a taken gesture; returns whether the native input should treat it as consumed.</summary>
    bool HandleGesture(PointerGesture gesture);

    /// <summary>Drops a taken gesture without committing it.</summary>
    void EndGesture();
}
