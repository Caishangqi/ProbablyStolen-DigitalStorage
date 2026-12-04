using System;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Host;

/// <summary>Tells why a stored entry's identity could not be read, for explanations shown to the player.</summary>
public interface IItemIdentityDiagnostics
{
    /// <summary>Gets why the key stands in for an unreadable identity, or null when it was read normally.</summary>
    ItemIdentityFallback? FallbackOf(ItemKey key);
}

/// <summary>Why one item's state could not be read. Holds only codes and names, never stored values.</summary>
public sealed class ItemIdentityFallback
{
    /// <summary>Creates a reason.</summary>
    /// <param name="failure">The reading failure, such as <c>EncodingRejected</c>.</param>
    /// <param name="rule">The refusing rule of a rejected encoding, such as <c>record_limit</c>; otherwise null.</param>
    /// <param name="at">Where reading stopped: the item, with the tag, feature or node when known; otherwise null.</param>
    /// <param name="merged">Whether the key is shared by every unreadable item with the same identifier.</param>
    public ItemIdentityFallback(string failure, string? rule = null, string? at = null, bool merged = false)
    {
        Failure = failure ?? throw new ArgumentNullException(nameof(failure));
        Rule = rule;
        At = at;
        Merged = merged;
    }

    /// <summary>Gets the reading failure.</summary>
    public string Failure { get; }

    /// <summary>Gets the refusing rule of a rejected encoding, or null.</summary>
    public string? Rule { get; }

    /// <summary>Gets where reading stopped, or null.</summary>
    public string? At { get; }

    /// <summary>
    /// Gets whether the key is shared by every unreadable item with the same identifier, so one entry may hold items
    /// whose states differ.
    /// </summary>
    public bool Merged { get; }
}
