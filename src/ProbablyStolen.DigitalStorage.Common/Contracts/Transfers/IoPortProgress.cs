using System;

namespace ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;

/// <summary>How far the current IO Port work is, or unknown.</summary>
public sealed class IoPortProgress
{
    private IoPortProgress(double? value) => Value = value;

    /// <summary>Progress that cannot be shown, such as while storage is unreadable.</summary>
    public static IoPortProgress Unknown { get; } = new(null);

    /// <summary>Gets the completed fraction from 0 to 1, or null when unknown.</summary>
    public double? Value { get; }

    /// <summary>
    /// Progress as an amount done against the amount still to do: done / (done + remaining). Nothing done and nothing
    /// left is complete.
    /// </summary>
    public static IoPortProgress FromAmounts(long done, long remaining)
    {
        if (done < 0) throw new ArgumentOutOfRangeException(nameof(done));
        if (remaining < 0) throw new ArgumentOutOfRangeException(nameof(remaining));
        var total = checked(done + remaining);
        return new IoPortProgress(total == 0 ? 1d : (double)done / total);
    }
}
