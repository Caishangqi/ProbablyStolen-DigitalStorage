namespace ProbablyStolen.DigitalStorage.Platform.Network;

/// <summary>Links an item to the network of a controller.</summary>
internal interface IGridLinkableHandler
{
    bool CanLink(GameItem item, GameItem controller);

    void Link(GameItem item, GameItem controller);

    /// <summary>Removes the link, including one that cannot be read.</summary>
    void Unlink(GameItem item);
}
