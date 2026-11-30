using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>Why saved bus configuration cannot be read.</summary>
public enum ImportBusConfigFailure
{
    /// <summary>The configuration was read.</summary>
    None,
    /// <summary>The schema tag names a version this build does not know.</summary>
    UnknownSchema,
    /// <summary>Only one of the schema and data tags is present.</summary>
    MissingTag,
    /// <summary>The data text starts with an unknown format version.</summary>
    UnknownVersion,
    /// <summary>A line does not have the expected fields or a field cannot be decoded.</summary>
    MalformedLine,
    /// <summary>Two lines name the same slot.</summary>
    DuplicateOrdinal,
    /// <summary>A value is outside its allowed range.</summary>
    ValueOutOfRange,
    /// <summary>Embedded rule text cannot be decoded.</summary>
    InvalidRules,
}

/// <summary>
/// Encodes bus configuration as versioned text for one item tag. Current writes emit <c>v3</c>; each further line is
/// one configured slot in ordinal order:
/// <c>ordinal TAB target TAB path TAB mode TAB keep TAB color TAB icon TAB name TAB itemRules TAB globalRules</c>.
/// Text fields are Base64 of UTF-8 and <c>-</c> stands for an absent value. Rule lists embed the partition rule text.
/// </summary>
public static class ImportBusConfigCodec
{
    private const string Version = "v3";
    private const string Absent = "-";
    private const int FieldCount = 10;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>Encodes a configuration in the current <c>v3</c> format.</summary>
    public static string Encode(ImportBusConfig config)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        var builder = new StringBuilder(Version);
        foreach (var slot in config.Slots)
        {
            builder.Append('\n')
                .Append(slot.Ordinal.ToString(CultureInfo.InvariantCulture)).Append('\t')
                .Append(slot.Target?.ToText() ?? Absent).Append('\t')
                .Append(Optional(slot.LastPath)).Append('\t')
                .Append(slot.Mode == PartitionMode.Whitelist ? 'W' : 'B').Append('\t')
                .Append(slot.Keep.ToString(CultureInfo.InvariantCulture)).Append('\t')
                .Append(slot.Color.ToHex()).Append('\t')
                .Append(slot.Appearance?.Field ?? slot.OpaqueAppearance ?? Absent).Append('\t')
                .Append(Optional(slot.Name)).Append('\t')
                .Append(Text(PartitionRuleCodec.Encode(slot.ItemRules))).Append('\t')
                .Append(Text(PartitionRuleCodec.Encode(slot.GlobalRules)));
        }

        return builder.ToString();
    }

    /// <summary>Decodes the active format.</summary>
    public static bool TryDecode(string? text, out ImportBusConfig config, out ImportBusConfigFailure failure) =>
        Decode(text, Version, out config, out failure);

    // Legacy records enter only through the native upgrade path.
    internal static bool TryProjectLegacy(int schema, string? text, out ImportBusConfig config, out ImportBusConfigFailure failure)
    {
        if (schema is 1 or 2) return Decode(text, schema == 1 ? "v1" : "v2", out config, out failure);
        config = ImportBusConfig.Empty;
        failure = ImportBusConfigFailure.UnknownSchema;
        return false;
    }

    private static bool Decode(string? text, string expectedHeader, out ImportBusConfig config, out ImportBusConfigFailure failure)
    {
        config = ImportBusConfig.Empty;
        if (text == null)
        {
            failure = ImportBusConfigFailure.MissingTag;
            return false;
        }

        var lines = text.Split('\n');
        if (lines[0] != expectedHeader)
        {
            failure = ImportBusConfigFailure.UnknownVersion;
            return false;
        }

        var slots = new List<ImportBusSlotConfig>(lines.Length - 1);
        var seen = new HashSet<int>();
        for (var index = 1; index < lines.Length; index++)
        {
            failure = DecodeLine(lines[index], expectedHeader, out var slot);
            if (failure != ImportBusConfigFailure.None) return false;
            if (!seen.Add(slot!.Ordinal))
            {
                failure = ImportBusConfigFailure.DuplicateOrdinal;
                return false;
            }

            slots.Add(slot);
        }

        config = ImportBusConfig.Of(slots);
        failure = ImportBusConfigFailure.None;
        return true;
    }

    /// <summary>Gets whether two configurations encode to the same text.</summary>
    public static bool SameAs(ImportBusConfig left, ImportBusConfig right) =>
        string.Equals(Encode(left), Encode(right), StringComparison.Ordinal);

    private static ImportBusConfigFailure DecodeLine(string line, string version, out ImportBusSlotConfig? slot)
    {
        slot = null;
        var fields = line.Split('\t');
        if (fields.Length != FieldCount) return ImportBusConfigFailure.MalformedLine;
        try
        {
            if (!TryStrictInt(fields[0], out var ordinal)) return ImportBusConfigFailure.MalformedLine;
            BusTargetKey? target = null;
            if (fields[1] != Absent)
            {
                if (!BusTargetKey.TryParse(fields[1], out var key) ||
                    version == "v1" && key.Kind != BusTargetKind.Item && fields[1] is not ("store:main" or "store:back" or "store:showcase"))
                    return ImportBusConfigFailure.MalformedLine;
                target = key;
            }

            var path = DecodeOptional(fields[2]);
            PartitionMode mode;
            switch (fields[3])
            {
                case "W":
                    mode = PartitionMode.Whitelist;
                    break;
                case "B":
                    mode = PartitionMode.Blacklist;
                    break;
                default:
                    return ImportBusConfigFailure.MalformedLine;
            }

            if (!TryStrictInt(fields[4], out var keep)) return ImportBusConfigFailure.MalformedLine;
            if (keep > ImportBusSlotConfig.MaximumKeep) return ImportBusConfigFailure.ValueOutOfRange;
            if (!BusSlotColor.TryParseHex(fields[5], out var color)) return ImportBusConfigFailure.MalformedLine;
            var name = DecodeOptional(fields[7]);
            var field = fields[6];
            var appearance = version == Version && field != Absent ? BusSlotAppearance.Decode(field) : null;
            if (version != Version && DecodeOptional(field) is { Length: 0 }) return ImportBusConfigFailure.ValueOutOfRange;
            if (!PartitionRuleCodec.TryDecode(DecodeText(fields[8]), out var itemRules) ||
                !PartitionRuleCodec.TryDecode(DecodeText(fields[9]), out var globalRules))
                return ImportBusConfigFailure.InvalidRules;
            if (itemRules.Count > ImportBusSlotConfig.ItemRuleCapacity) return ImportBusConfigFailure.ValueOutOfRange;

            slot = new ImportBusSlotConfig(ordinal, target, path, mode, keep, color, appearance, name, itemRules, globalRules,
                version == Version && field != Absent && appearance == null ? field : null);
            return ImportBusConfigFailure.None;
        }
        catch (Exception error) when (error is FormatException or DecoderFallbackException)
        {
            return ImportBusConfigFailure.MalformedLine;
        }
        catch (ArgumentException)
        {
            return ImportBusConfigFailure.ValueOutOfRange;
        }
    }

    private static string Optional(string? value) => value == null ? Absent : Text(value);

    private static string? DecodeOptional(string token) => token == Absent ? null : DecodeText(token);

    // Rejects signs and leading zeros so every accepted line re-encodes to the same text.
    private static bool TryStrictInt(string text, out int value)
    {
        value = 0;
        if (text.Length == 0 || (text.Length > 1 && text[0] == '0')) return false;
        foreach (var ch in text)
            if (ch < '0' || ch > '9') return false;
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static string Text(string value) => Convert.ToBase64String(Utf8.GetBytes(value));

    private static string DecodeText(string token) => Utf8.GetString(Convert.FromBase64String(token));
}
