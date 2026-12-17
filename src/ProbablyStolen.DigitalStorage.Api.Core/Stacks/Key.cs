namespace ProbablyStolen.DigitalStorage.Api.Stacks;

/// <summary>
/// Identifies one kind of thing a storage network can hold, such as an item definition with its state or one liquid.
/// The amounts of a key are counted in the base unit of its <see cref="KeyType"/>.
/// </summary>
public abstract class Key
{
    /// <summary>Gets the type this key belongs to.</summary>
    public abstract KeyType GetKeyType();

    /// <summary>Gets the identity used for ordinal indexing; keys with different state may share it.</summary>
    public abstract string GetPrimaryKey();

    /// <summary>Gets the stable identifier of the item definition or liquid.</summary>
    public abstract string GetId();

    /// <summary>Gets how many base units make one displayed unit.</summary>
    public int GetAmountPerUnit() => GetKeyType().GetAmountPerUnit();

    /// <summary>Gets how many base units one storage byte holds.</summary>
    public int GetAmountPerByte() => GetKeyType().GetAmountPerByte();

    /// <summary>Gets the base units moved by one ordinary operation.</summary>
    public int GetAmountPerOperation() => GetKeyType().GetAmountPerOperation();

    /// <summary>Gets the symbol of the displayed unit, or an empty string for counted things.</summary>
    public string GetUnitSymbol() => GetKeyType().GetUnitSymbol();

    /// <summary>Gets the unit a slot label of <paramref name="amount"/> is written in.</summary>
    public string GetUnitSymbol(long amount) => GetKeyType().GetUnitSymbol(amount);

    /// <summary>Formats an amount of this key in base units.</summary>
    public virtual string FormatAmount(long amount, AmountFormat format) => GetKeyType().FormatAmount(amount, format);

    /// <summary>Gets whether <paramref name="stack"/> holds this key.</summary>
    public bool Matches(GenericStack? stack) => stack != null && Equals(stack.What);
}
