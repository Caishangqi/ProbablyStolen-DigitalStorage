using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

/// <summary>The kind of a partition value.</summary>
public enum PartitionValueKind
{
    /// <summary>A stable text value: an item identifier, a type or an enum value.</summary>
    Text = 0,

    /// <summary>A whole number.</summary>
    Number = 1,

    /// <summary>Two or more stable text values, any of which may match, such as several item types.</summary>
    TextSet = 2
}

/// <summary>The target of a partition condition. Booleans carry no target; the operator says "is" or "is not".</summary>
public sealed class PartitionValue : IEquatable<PartitionValue>
{
    private static readonly IReadOnlyList<string> NoTexts = Array.Empty<string>();

    private PartitionValue(PartitionValueKind kind, string? text, long number, IReadOnlyList<string>? texts = null)
    {
        Kind = kind;
        Text = text;
        Number = number;
        Texts = texts ?? (text == null ? NoTexts : new[] { text });
    }

    /// <summary>Gets the kind.</summary>
    public PartitionValueKind Kind { get; }

    /// <summary>Gets the text of a text value; null for a set.</summary>
    public string? Text { get; }

    /// <summary>Gets the texts of a set in ordinal order, the single text of a text value, or none for a number.</summary>
    public IReadOnlyList<string> Texts { get; }

    /// <summary>Gets the number of a number value.</summary>
    public long Number { get; }

    /// <summary>Creates a text value; empty text is not a value.</summary>
    public static PartitionValue Of(string text) =>
        string.IsNullOrEmpty(text) ? throw new ArgumentException("A text value is not empty.", nameof(text))
            : new PartitionValue(PartitionValueKind.Text, text, 0);

    /// <summary>Reads a trimmed, optionally signed ASCII decimal Int64.</summary>
    public static bool TryParseNumber(string? text, out long number)
    {
        number = 0;
        var value = text.AsSpan().Trim();
        if (value.IsEmpty) return false;
        var digits = value[0] is '+' or '-' ? value.Slice(1) : value;
        if (digits.IsEmpty) return false;
        foreach (var digit in digits)
            if (digit is < '0' or > '9') return false;
        return long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number);
    }

    /// <summary>Creates a number value.</summary>
    public static PartitionValue Of(long number) => new(PartitionValueKind.Number, null, number);

    /// <summary>
    /// Creates a value matching any of <paramref name="texts"/>. One distinct text gives a plain text value, so a
    /// single choice is stored as before; two or more give a set.
    /// </summary>
    public static PartitionValue OfAny(IEnumerable<string> texts)
    {
        if (texts == null) throw new ArgumentNullException(nameof(texts));
        var list = texts.Where(text => !string.IsNullOrEmpty(text)).Distinct(StringComparer.Ordinal)
            .OrderBy(text => text, StringComparer.Ordinal).ToArray();
        return list.Length switch
        {
            0 => throw new ArgumentException("A value needs at least one text.", nameof(texts)),
            1 => Of(list[0]),
            _ => new PartitionValue(PartitionValueKind.TextSet, null, 0, Array.AsReadOnly(list))
        };
    }

    /// <inheritdoc />
    public bool Equals(PartitionValue? other) =>
        other != null && Kind == other.Kind && string.Equals(Text, other.Text, StringComparison.Ordinal) && Number == other.Number &&
        Texts.SequenceEqual(other.Texts, StringComparer.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as PartitionValue);

    /// <inheritdoc />
    public override int GetHashCode() => Kind == PartitionValueKind.Number
        ? Number.GetHashCode()
        : Texts.Aggregate(17, (hash, text) => hash * 31 + StringComparer.Ordinal.GetHashCode(text));

    /// <inheritdoc />
    public override string ToString() => Kind == PartitionValueKind.Number
        ? Number.ToString(CultureInfo.InvariantCulture)
        : string.Join(", ", Texts);
}

/// <summary>What the player knows about one attribute of an item.</summary>
public sealed class AttributeValue
{
    private static readonly IReadOnlyCollection<string> NoTexts = Array.Empty<string>();

    private AttributeValue(bool isKnown, string? text, bool flag, long number, IReadOnlyCollection<string>? texts, long? tagNumber = null)
    {
        IsKnown = isKnown;
        Text = text;
        Flag = flag;
        Number = number;
        TagNumber = tagNumber;
        Texts = texts ?? NoTexts;
    }

    /// <summary>Gets an attribute the player cannot see, or that could not be read.</summary>
    public static AttributeValue Unknown { get; } = new(false, null, false, 0, null);

    /// <summary>Gets whether the value is known.</summary>
    public bool IsKnown { get; }

    /// <summary>Gets a known text value.</summary>
    public string? Text { get; }

    /// <summary>Gets the numeric projection of a known, enabled tag when it has one.</summary>
    public long? TagNumber { get; }

    internal static AttributeValue OfTag(string text, long? number) => new(true, text, false, 0, null, number);

    /// <summary>Gets a known boolean value.</summary>
    public bool Flag { get; }

    /// <summary>Gets a known number value.</summary>
    public long Number { get; }

    /// <summary>Gets a known set of texts, such as item types.</summary>
    public IReadOnlyCollection<string> Texts { get; }

    /// <summary>Creates a known text value.</summary>
    public static AttributeValue Of(string text) =>
        new(true, text ?? throw new ArgumentNullException(nameof(text)), false, 0, null);

    /// <summary>Creates a known boolean value.</summary>
    public static AttributeValue Of(bool flag) => new(true, null, flag, 0, null);

    /// <summary>Creates a known number value.</summary>
    public static AttributeValue Of(long number) => new(true, null, false, number, null);

    /// <summary>Creates a known set of texts; an empty set is known to contain nothing.</summary>
    public static AttributeValue OfSet(IEnumerable<string> texts)
    {
        if (texts == null) throw new ArgumentNullException(nameof(texts));
        var set = new HashSet<string>(texts.Where(text => !string.IsNullOrEmpty(text)), StringComparer.Ordinal);
        return new AttributeValue(true, null, false, 0, set);
    }
}
