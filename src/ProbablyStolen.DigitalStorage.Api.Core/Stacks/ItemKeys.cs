using System.Globalization;

namespace ProbablyStolen.DigitalStorage.Api.Stacks;

/// <summary>The item key type. Items are counted one by one; a storage byte holds eight units of item area.</summary>
public sealed class ItemKeys : KeyType
{
    /// <summary>Gets the item type.</summary>
    public static readonly ItemKeys Instance = new();

    private ItemKeys() : base("items", typeof(ItemKey), "key_type_items")
    {
    }

    /// <inheritdoc />
    /// <remarks>Slot labels keep at most four characters, three in a large font, with K, M and larger suffixes.</remarks>
    public override string FormatAmount(long amount, AmountFormat format) => format switch
    {
        AmountFormat.Slot => ReadableNumberConverter.Format(amount, 4),
        AmountFormat.SlotLargeFont => ReadableNumberConverter.Format(amount, 3),
        _ => amount.ToString(CultureInfo.InvariantCulture),
    };
}
