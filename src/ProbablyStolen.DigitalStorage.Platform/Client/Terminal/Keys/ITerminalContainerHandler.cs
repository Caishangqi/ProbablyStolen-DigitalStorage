using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Keys;

/// <summary>
/// How a storage view lets player containers of one key type exchange contents with the network while they are
/// dragged over its grid. A key handler implements it when its key type has a container strategy.
/// </summary>
internal interface ITerminalContainerHandler
{
    /// <summary>
    /// Updates the preview of the dragged items over the grid; returns true when a right click pours, which takes the
    /// right click and the wheel from the native drag.
    /// </summary>
    bool Hover(IReadOnlyList<GameItem> items, bool group);

    /// <summary>Drops the preview once the drag leaves the grid or ends.</summary>
    void Leave();

    /// <summary>Changes the requested amount by wheel notches.</summary>
    void Wheel(float steps);

    /// <summary>Pours the items, whose native drag has already ended with each item back in place.</summary>
    void Pour(IReadOnlyList<GameItem> items, bool group);

    /// <summary>
    /// Offered a single item released over the grid; returns true when the release exchanged contents instead of
    /// storing the item.
    /// </summary>
    bool TryRelease(GameItem item);

    /// <summary>Gets the lines this container adds to the drop hint, or null when the drag is none of its own.</summary>
    ContainerDragHint? Hint();
}
