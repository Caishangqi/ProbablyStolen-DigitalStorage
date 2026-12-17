using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Api.Storage;

/// <summary>
/// Items are native roots that carry internal state, so they cannot be recreated from a key: insertion takes the
/// caller's root and extraction moves stored roots into the caller's inventory.
/// </summary>
/// <remarks>
/// Main thread only. Every call goes through the same atomic root transfer as the terminal: a unit either stays where
/// it was or ends in the destination. An offline network, an unavailable cell or a save that is still decoding reports
/// <see cref="StorageStatus.Unavailable"/>, never an empty inventory or a success. <see cref="Actionable.Simulate"/>
/// changes nothing.
/// </remarks>
public interface IStorage
{
    /// <summary>Gets whether this storage should receive the type before storage that does not prefer it.</summary>
    bool IsPreferredStorageFor(ItemKey what, IActionSource source);

    /// <summary>
    /// Stores a whole root that is not yet in this network, under the terminal's rules for what may be stored and which
    /// inventories it may come from. Only <paramref name="units"/> equal to the root's unit count is accepted; a part of
    /// a stack reports <see cref="StorageStatus.Rejected"/>. <see cref="StorageStatus.Partial"/> is possible only for an
    /// inventory whose owner hands items over one at a time.
    /// </summary>
    StorageResult Insert(GameItem root, int units, Actionable mode, IActionSource source);

    /// <summary>
    /// Moves stored roots of a type into <paramref name="destination"/>, lowest drive priority first, until at least
    /// <paramref name="amount"/> units moved. Whole roots move, so more than requested can arrive. When the destination
    /// has no room for a whole root, part of it may still top up stacks of the same item there; the rest stays stored.
    /// </summary>
    StorageResult Extract(ItemKey what, long amount, GameGridInventory destination, Actionable mode, IActionSource source);

    /// <summary>
    /// Moves one chosen stored root into <paramref name="destination"/>; no other root of the same type moves.
    /// <paramref name="units"/> must equal the root's unit count: the game's stack split does not keep item state, so the
    /// API never splits a new stack off (asking for a part reports <see cref="StorageStatus.Rejected"/>). Units may top up
    /// stacks the destination already holds; if the rest then finds no place, it stays stored and the result is
    /// <see cref="StorageStatus.Partial"/> with the units that moved. A root that is not stored in this network
    /// reports <see cref="StorageStatus.NotStored"/>.
    /// </summary>
    StorageResult ExtractRoot(GameItem root, int units, GameGridInventory destination, Actionable mode, IActionSource source);

    /// <summary>
    /// Adds the stored units of every type to the counter. Returns <see cref="StorageStatus.Done"/>, or the reason the
    /// network could not be read (<see cref="StorageStatus.Unavailable"/>, <see cref="StorageStatus.WrongThread"/>), in
    /// which case nothing is added: an unreadable network is not an empty one.
    /// </summary>
    StorageStatus GetAvailableStacks(KeyCounter output);

    /// <summary>
    /// Adds every stored root that <see cref="ExtractRoot"/> may move to <paramref name="output"/>, so a caller with
    /// its own item scan can offer stored goods. The roots stay where they are: read them, never move them natively.
    /// Returns <see cref="StorageStatus.Done"/>, or the reason the network could not be read, in which case nothing is
    /// added: an unreadable network is not an empty one.
    /// </summary>
    StorageStatus GetStoredRoots(ICollection<GameItem> output);

    /// <summary>Gets a short description for logs.</summary>
    string GetDescription();
}
