using System;

namespace ProbablyStolen.DigitalStorage.Api.Stacks;

/// <summary>
/// A kind of key with its own unit and storage cost. Only the built-in item and fluid types exist; see
/// <see cref="KeyTypes"/>.
/// </summary>
public abstract class KeyType
{
    /// <summary>Creates a key type.</summary>
    /// <param name="id">The stable type identifier, also used in saved terminal settings.</param>
    /// <param name="keyClass">The key class that represents stored amounts of this type.</param>
    /// <param name="descriptionKey">The localization key of the type name.</param>
    protected KeyType(string id, Type keyClass, string descriptionKey)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A key type identifier is required.", nameof(id));
        Id = id;
        KeyClass = keyClass ?? throw new ArgumentNullException(nameof(keyClass));
        DescriptionKey = descriptionKey ?? throw new ArgumentNullException(nameof(descriptionKey));
    }

    /// <summary>Gets the stable type identifier.</summary>
    public string Id { get; }

    /// <summary>Gets the key class that represents stored amounts of this type.</summary>
    public Type KeyClass { get; }

    /// <summary>Gets the localization key of the type name.</summary>
    public string DescriptionKey { get; }

    /// <summary>Gets the item type.</summary>
    public static KeyType Items() => ItemKeys.Instance;

    /// <summary>Gets the fluid type.</summary>
    public static KeyType Fluids() => FluidKeys.Instance;

    /// <summary>Gets the base units moved by one ordinary operation.</summary>
    public virtual int GetAmountPerOperation() => 1;

    /// <summary>Gets how many base units one storage byte holds.</summary>
    public virtual int GetAmountPerByte() => 8;

    /// <summary>Gets how many base units make one displayed unit.</summary>
    public virtual int GetAmountPerUnit() => 1;

    /// <summary>Gets the symbol of the displayed unit, or an empty string for counted things.</summary>
    public virtual string GetUnitSymbol() => string.Empty;

    /// <summary>
    /// Gets the unit a slot label of <paramref name="amount"/> is written in, shown beside the number that
    /// <see cref="FormatAmount"/> writes for a slot; an empty string for counted things. By default it is the
    /// displayed unit.
    /// </summary>
    public virtual string GetUnitSymbol(long amount) => GetUnitSymbol();

    /// <summary>Formats an amount in base units.</summary>
    public abstract string FormatAmount(long amount, AmountFormat format);

    /// <summary>Gets whether <paramref name="key"/> belongs to this type.</summary>
    /// <remarks>Decided by the key's own type rather than its class, so display-only keys can join a type.</remarks>
    public bool Contains(Key? key) => key != null && ReferenceEquals(key.GetKeyType(), this);

    /// <summary>Gets <paramref name="key"/> as <typeparamref name="T"/> when it belongs to this type.</summary>
    public T? TryCast<T>(Key? key) where T : Key => Contains(key) ? key as T : null;

    /// <inheritdoc />
    public override string ToString() => Id;
}
