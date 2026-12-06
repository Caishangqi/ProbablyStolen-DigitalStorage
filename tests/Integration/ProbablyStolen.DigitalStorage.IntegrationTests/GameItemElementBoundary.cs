using System;

public sealed class GameItemElement : GameItem
{
    internal GameItemElement(string identifier) : base(identifier) { }
    internal bool Destroyed { get; set; }
    internal bool IsDestroyed() => Destroyed;
    internal bool MayHaveValidInventorySlot(GameItem item) => throw new InvalidOperationException("unexpected container search");
    internal SlotMarker? TryFindOneValidInventorySlot(GameItem item) => throw new InvalidOperationException("unexpected container search");
}
