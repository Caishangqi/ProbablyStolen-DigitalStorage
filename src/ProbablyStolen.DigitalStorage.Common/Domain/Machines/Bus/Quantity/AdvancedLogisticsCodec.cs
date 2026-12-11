using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

/// <summary>The outcome of reading the quantity limits stored on a bus.</summary>
public enum AdvancedLogisticsReadStatus
{
    /// <summary>The text was read.</summary>
    Ok,

    /// <summary>No limits are stored.</summary>
    Missing,

    /// <summary>The text cannot be read; it stays as it is and every rule with limits moves nothing.</summary>
    Unreadable,
}

/// <summary>Stored quantity limits, or why they could not be read.</summary>
public sealed class AdvancedLogisticsReadResult
{
    private AdvancedLogisticsReadResult(AdvancedLogisticsReadStatus status, AdvancedLogisticsConfig? config, string? reason)
    {
        Status = status;
        Config = config;
        Reason = reason;
    }

    /// <summary>Gets the status.</summary>
    public AdvancedLogisticsReadStatus Status { get; }

    /// <summary>Gets the limits, empty when missing, or null when unreadable.</summary>
    public AdvancedLogisticsConfig? Config { get; }

    /// <summary>Gets a short, data-free reason for diagnostics when unreadable.</summary>
    public string? Reason { get; }

    internal static AdvancedLogisticsReadResult Ok(AdvancedLogisticsConfig config) => new(AdvancedLogisticsReadStatus.Ok, config, null);

    internal static AdvancedLogisticsReadResult Missing() => new(AdvancedLogisticsReadStatus.Missing, AdvancedLogisticsConfig.Empty, null);

    internal static AdvancedLogisticsReadResult Unreadable(string reason) => new(AdvancedLogisticsReadStatus.Unreadable, null, reason);
}

/// <summary>
/// Encodes the quantity limits of a bus as text: <c>v1</c>, then one line per rule with limits,
/// <c>rule TAB ruleId TAB sourceFloor TAB targetCeiling TAB restockThreshold TAB transferChunk</c>, in rule
/// identifier order. The rule id is Base64 of UTF-8. Each limit is <c>-</c> when not set, <c>?</c> while it waits for
/// a number, or a number from 0 to 999 without leading zeros, so every accepted text encodes back to itself.
/// </summary>
public static class AdvancedLogisticsCodec
{
    /// <summary>The longest text accepted.</summary>
    public const int MaxLength = 16384;

    private const string Version = "v1";
    private const string RulePrefix = "rule";
    private const string UnsetToken = "-";
    private const string PendingToken = "?";
    private const int FieldCount = 2 + AdvancedLogisticsNode.KindCount;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>Encodes limits; returns null when there are none, so the caller removes the tag.</summary>
    /// <exception cref="ArgumentException">The text would exceed <see cref="MaxLength"/>.</exception>
    public static string? Encode(AdvancedLogisticsConfig config)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        if (config.Count == 0) return null;
        var builder = new StringBuilder(Version);
        foreach (var node in config.Nodes)
        {
            builder.Append('\n').Append(RulePrefix).Append('\t').Append(Convert.ToBase64String(Utf8.GetBytes(node.RuleId)));
            for (var kind = 0; kind < AdvancedLogisticsNode.KindCount; kind++)
                builder.Append('\t').Append(Token(node.Get((QuantityKind)kind)));
        }

        if (builder.Length > MaxLength) throw new ArgumentException("The limits exceed the stored text length.", nameof(config));
        return builder.ToString();
    }

    /// <summary>Reads stored text; null or empty text means no limits.</summary>
    public static AdvancedLogisticsReadResult Decode(string? text)
    {
        if (string.IsNullOrEmpty(text)) return AdvancedLogisticsReadResult.Missing();
        if (text!.Length > MaxLength) return AdvancedLogisticsReadResult.Unreadable("too_long");
        var lines = text.Split('\n');
        if (lines[0] != Version) return AdvancedLogisticsReadResult.Unreadable("unknown_version");
        var nodes = new List<AdvancedLogisticsNode>(lines.Length - 1);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? previous = null;
        for (var index = 1; index < lines.Length; index++)
        {
            var fields = lines[index].Split('\t');
            if (fields.Length != FieldCount || fields[0] != RulePrefix || DecodeText(fields[1]) is not { Length: > 0 } ruleId)
                return AdvancedLogisticsReadResult.Unreadable("malformed_line");
            if (!seen.Add(ruleId)) return AdvancedLogisticsReadResult.Unreadable("duplicate_rule");
            if (previous != null && string.CompareOrdinal(previous, ruleId) > 0)
                return AdvancedLogisticsReadResult.Unreadable("unordered_rules");
            previous = ruleId;
            var limits = new QuantityLimit[AdvancedLogisticsNode.KindCount];
            for (var kind = 0; kind < limits.Length; kind++)
                if (!TryLimit(fields[2 + kind], out limits[kind])) return AdvancedLogisticsReadResult.Unreadable("bad_limit");
            var node = new AdvancedLogisticsNode(ruleId, limits[0], limits[1], limits[2], limits[3]);
            if (node.IsEmpty) return AdvancedLogisticsReadResult.Unreadable("empty_node");
            nodes.Add(node);
        }

        return nodes.Count == 0
            ? AdvancedLogisticsReadResult.Unreadable("no_rules")
            : AdvancedLogisticsReadResult.Ok(AdvancedLogisticsConfig.Of(nodes));
    }

    private static string Token(QuantityLimit limit) =>
        limit.Value is { } value ? value.ToString(CultureInfo.InvariantCulture) : limit.IsPending ? PendingToken : UnsetToken;

    private static bool TryLimit(string token, out QuantityLimit limit)
    {
        limit = QuantityLimit.Unset;
        switch (token)
        {
            case UnsetToken:
                return true;
            case PendingToken:
                limit = QuantityLimit.Pending;
                return true;
        }

        if (token.Length > 1 && token[0] == '0') return false;
        return QuantityLimit.TryParse(token, out limit) && token.Trim().Length == token.Length;
    }

    private static string? DecodeText(string token)
    {
        try
        {
            return Utf8.GetString(Convert.FromBase64String(token));
        }
        catch (Exception error) when (error is FormatException or ArgumentException)
        {
            return null;
        }
    }
}
