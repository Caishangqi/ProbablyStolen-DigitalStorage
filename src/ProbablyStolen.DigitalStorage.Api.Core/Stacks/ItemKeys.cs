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
    public override string FormatAmount(long amount, AmountFormat format) => amount.ToString(CultureInfo.InvariantCulture);
}
