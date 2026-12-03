using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Items;

/// <summary>Keys for items whose full state cannot be read. They exist only while the game runs and are never saved.</summary>
internal static class FallbackItemKey
{
    private const string UniqueComponent = "digital_storage.unique";
    private const string UnidentifiedComponent = "digital_storage.unidentified";
    private const string UnverifiedComponent = "digital_storage.unverified";

    /// <summary>A key of one unreadable item alone.</summary>
    internal static ItemKey Create(string? identifier, string serial) => string.IsNullOrWhiteSpace(identifier)
        ? ItemKey.Of("unknown", UnidentifiedComponent, serial)
        : ItemKey.Of(identifier!, UniqueComponent, serial);

    /// <summary>
    /// The key shared by every unreadable item with this identifier. Their states may differ, so it never equals a key
    /// read in full.
    /// </summary>
    internal static ItemKey CreateUnverified(string identifier) => ItemKey.Of(identifier, UnverifiedComponent, "");

    internal static bool IsUnverified(ItemKey key) => !key.IsCanonical &&
        key.Components.Any(component => component.Key == UnverifiedComponent);

    internal static bool HasIdentifier(ItemKey key) => key.IsCanonical ||
        !key.Components.Any(component => component.Key == UnidentifiedComponent);
}
