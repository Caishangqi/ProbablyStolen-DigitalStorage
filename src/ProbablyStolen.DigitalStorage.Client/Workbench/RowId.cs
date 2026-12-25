using System;
using System.Globalization;

namespace ProbablyStolen.DigitalStorage.Client.Workbench;

/// <summary>
/// Identifies one condition row while its editor is open. It stays with the row when other rows are added or removed
/// and is never saved.
/// </summary>
public readonly struct RowId : IEquatable<RowId>
{
    private readonly int _value;

    internal RowId(int value) => _value = value;

    /// <inheritdoc />
    public bool Equals(RowId other) => _value == other._value;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RowId other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => _value;

    /// <inheritdoc />
    public override string ToString() => _value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Compares two identifiers.</summary>
    public static bool operator ==(RowId left, RowId right) => left.Equals(right);

    /// <summary>Compares two identifiers.</summary>
    public static bool operator !=(RowId left, RowId right) => !left.Equals(right);
}
