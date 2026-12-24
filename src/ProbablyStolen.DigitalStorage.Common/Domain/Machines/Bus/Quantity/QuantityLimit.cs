using System;
using System.Globalization;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

/// <summary>
/// One quantity limit of a rule: not set, added but still waiting for a number, or a number. An item rule counts units
/// in [<see cref="Min"/>, <see cref="Max"/>], a fluid rule microlitres up to <see cref="MaxVolume"/>. Zero is a real
/// limit; a waiting limit is not zero.
/// </summary>
public readonly struct QuantityLimit : IEquatable<QuantityLimit>
{
    /// <summary>The smallest value.</summary>
    public const int Min = 0;

    /// <summary>The largest number of units.</summary>
    public const int Max = 999;

    /// <summary>The largest volume in microlitres, one million litres.</summary>
    public const long MaxVolume = 1_000_000_000_000;

    private enum State : byte
    {
        Unset,
        Pending,
        Value,
    }

    private readonly State _state;
    private readonly long _value;

    private QuantityLimit(State state, long value)
    {
        _state = state;
        _value = value;
    }

    /// <summary>Gets a limit that is not set.</summary>
    public static QuantityLimit Unset => default;

    /// <summary>Gets a limit the player added without a number yet.</summary>
    public static QuantityLimit Pending => new(State.Pending, 0);

    /// <summary>Creates a limit of a number of units.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside the allowed range.</exception>
    public static QuantityLimit Of(int value)
    {
        if (value < Min || value > Max) throw new ArgumentOutOfRangeException(nameof(value));
        return new QuantityLimit(State.Value, value);
    }

    /// <summary>Creates a limit of a volume in microlitres.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside the allowed range.</exception>
    public static QuantityLimit OfVolume(long microlitres)
    {
        if (microlitres < Min || microlitres > MaxVolume) throw new ArgumentOutOfRangeException(nameof(microlitres));
        return new QuantityLimit(State.Value, microlitres);
    }

    /// <summary>Gets whether the limit is set, with or without a number.</summary>
    public bool IsSet => _state != State.Unset;

    /// <summary>Gets whether the limit was added and still waits for a number.</summary>
    public bool IsPending => _state == State.Pending;

    /// <summary>Gets the number, or null when the limit is not set or still waiting.</summary>
    public long? Value => _state == State.Value ? _value : null;

    /// <summary>
    /// Parses player input as a number of units. Returns false for text that is not a whole number in range, so the caller keeps the
    /// previous value.
    /// </summary>
    public static bool TryParse(string? text, out QuantityLimit limit)
    {
        limit = Unset;
        if (text == null) return false;
        var trimmed = text.Trim();
        if (trimmed.Length == 0 || trimmed.Length > 3) return false;
        foreach (var ch in trimmed)
            if (ch < '0' || ch > '9') return false;
        limit = Of(int.Parse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture));
        return true;
    }

    /// <inheritdoc />
    public bool Equals(QuantityLimit other) => _state == other._state && _value == other._value;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is QuantityLimit other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(_state, _value);

    /// <inheritdoc />
    public override string ToString() => _state switch
    {
        State.Unset => "unset",
        State.Pending => "pending",
        _ => _value.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>Compares two limits.</summary>
    public static bool operator ==(QuantityLimit left, QuantityLimit right) => left.Equals(right);

    /// <summary>Compares two limits.</summary>
    public static bool operator !=(QuantityLimit left, QuantityLimit right) => !left.Equals(right);
}
