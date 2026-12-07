using System;

namespace ProbablyStolen.DigitalStorage.Platform.Events;

internal readonly struct ItemStored
{
    internal ItemStored(GameItem root, GameItem cell, int units) => (Root, Cell, Units) = (root, cell, units);

    internal GameItem Root { get; }
    internal GameItem Cell { get; }
    internal int Units { get; }

    internal bool Contains(GameItem item) => ReferenceEquals(item, Root) ||
        item.parentInventory is { } home && GraphUtils.FindParentEquals(home, Root);
}
