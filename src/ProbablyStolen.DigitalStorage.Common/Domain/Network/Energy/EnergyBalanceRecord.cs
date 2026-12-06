using System;
using System.Globalization;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;

/// <summary>
/// The saved text of a controller buffer, <c>schema,ownerId,amount</c>. The owner is the machine's unique ID: a
/// cloned machine keeps the text but has its own ID, so its copy reads as empty instead of duplicating energy.
/// </summary>
public static class EnergyBalanceRecord
{
    /// <summary>The only schema written and read.</summary>
    public const int Schema = 1;

    /// <summary>The longest text that is read; longer text is malformed.</summary>
    public const int MaximumLength = 64;

    /// <summary>Writes the record of <paramref name="amount"/> owned by <paramref name="ownerId"/>.</summary>
    public static string Encode(long ownerId, long amount)
    {
        if (ownerId < 0) throw new ArgumentOutOfRangeException(nameof(ownerId));
        if (amount < 0 || amount > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(amount));
        return FormattableString.Invariant($"{Schema},{ownerId},{amount}");
    }

    /// <summary>Reads a record for the machine with <paramref name="ownerId"/>.</summary>
    /// <returns>False when the text is malformed; it must then be left as it is and reported unavailable.</returns>
    public static bool TryDecode(string? text, long ownerId, out long amount)
    {
        amount = 0;
        if (text == null || text.Length > MaximumLength) return false;
        var fields = text.Split(',');
        if (fields.Length != 3 || !Parse(fields[0], out var schema) || schema != Schema ||
            !Parse(fields[1], out var owner) || !Parse(fields[2], out var value) || value > int.MaxValue)
            return false;
        // Only the canonical form is accepted, so leading zeros or signs never alias another record.
        if (!string.Equals(FormattableString.Invariant($"{schema},{owner},{value}"), text, StringComparison.Ordinal))
            return false;
        amount = owner == ownerId && owner != 0 ? value : 0;
        return true;
    }

    private static bool Parse(string field, out long value) =>
        long.TryParse(field, NumberStyles.None, CultureInfo.InvariantCulture, out value);
}
