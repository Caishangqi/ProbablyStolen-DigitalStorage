using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Items;

internal static class FallbackItemKey
{
    private const string UniqueComponent = "digital_storage.unique";
    private const string UnidentifiedComponent = "digital_storage.unidentified";

    internal static ItemKey Create(string? identifier, string serial) => string.IsNullOrWhiteSpace(identifier)
        ? ItemKey.Of("unknown", UnidentifiedComponent, serial)
        : ItemKey.Of(identifier!, UniqueComponent, serial);

    internal static bool HasIdentifier(ItemKey key) => key.IsCanonical ||
        !key.Components.Any(component => component.Key == UnidentifiedComponent);
}
