using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// Text form of a fluid cell's rule slots. The first line is <c>next=&lt;id&gt;</c>; each further line is one slot,
/// tab-separated: id, grid cell, recipe, conditions, partition name, terminal name, automatic naming, automatic name size, color.
/// Names and liquid ids are percent-encoded. Any invalid text is refused whole: a damaged partition never reads as an
/// empty one.
/// </summary>
public static class FluidPartitionCodec
{
    /// <summary>The longest text accepted.</summary>
    public const int MaxTextLength = 64 * 1024;

    /// <summary>The maximum rules supported by any fluid cell bay.</summary>
    public const int MaxSlotLines = 1893;

    /// <summary>Formats a configuration.</summary>
    public static string Format(FluidPartitionConfig config)
    {
        if (!TryFormat(config, out var text)) throw new ArgumentException("Fluid partition exceeds the codec bounds.", nameof(config));
        return text!;
    }

    /// <summary>Formats a partition only if its text fits the codec bounds.</summary>
    public static bool TryFormat(FluidPartitionConfig config, out string? text)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        text = null;
        if (config.Slots.Count > MaxSlotLines || config.Positions.Any(position => position >= MaxSlotLines)) return false;
        var builder = new StringBuilder("next=").Append(Number(config.NextSlotId));
        for (var index = 0; index < config.Slots.Count; index++)
        {
            var slot = config.Slots[index];
            builder.Append('\n').Append(Number(slot.SlotId)).Append('\t')
                .Append(Number(config.Positions[index])).Append('\t')
                .Append(string.Join(",", slot.BaseRecipe.Select(key => Escape(key.LiquidId)))).Append('\t')
                .Append(string.Join(",", slot.Conditions.Select(FormatCondition))).Append('\t')
                .Append(Escape(slot.PartitionName)).Append('\t')
                .Append(slot.TerminalName == null ? string.Empty : Escape(slot.TerminalName)).Append('\t')
                .Append(slot.AutoNameEnabled ? '1' : '0').Append('\t')
                .Append(Number(slot.AutoNameMax)).Append('\t')
                .Append(slot.ColorMode == FluidColorMode.Custom ? slot.CustomRgb!.Value.ToString("x6", CultureInfo.InvariantCulture) : "auto");
            if (builder.Length > MaxTextLength) return false;
        }

        text = builder.ToString();
        return true;
    }

    /// <summary>Strictly parses a configuration for a cell with <paramref name="capacity"/> slots.</summary>
    public static bool TryParse(string? text, int capacity, out FluidPartitionConfig? config)
    {
        config = null;
        if (string.IsNullOrEmpty(text) || text!.Length > MaxTextLength || capacity < 1) return false;
        var lines = text.Split('\n');
        if (lines.Length - 1 > Math.Min(capacity, MaxSlotLines)) return false;
        if (!lines[0].StartsWith("next=", StringComparison.Ordinal) || !TryNumber(lines[0].Substring(5), out var next)) return false;
        var slots = new List<(int Position, FluidRuleSlot Slot)>();
        for (var index = 1; index < lines.Length; index++)
        {
            if (!TryParseSlot(lines[index], out var position, out var slot) || position >= MaxSlotLines) return false;
            slots.Add((position, slot!));
        }

        try
        {
            config = FluidPartitionConfig.Of(capacity, slots, next);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool TryParseSlot(string line, out int position, out FluidRuleSlot? slot)
    {
        slot = null;
        var fields = line.Split('\t');
        position = -1;
        if (fields.Length != 9 || !TryNumber(fields[0], out var id) || !TryNumber(fields[1], out position) ||
            fields[2].Length == 0) return false;
        var recipe = new List<FluidKey>();
        foreach (var part in fields[2].Split(','))
        {
            if (!TryUnescape(part, out var liquid) || string.IsNullOrWhiteSpace(liquid)) return false;
            recipe.Add(FluidKey.Of(liquid!));
        }

        var conditions = new List<FluidCondition>();
        if (fields[3].Length > 0)
        {
            foreach (var part in fields[3].Split(','))
            {
                if (!TryParseCondition(part, out var condition)) return false;
                conditions.Add(condition!);
            }
        }

        if (!TryUnescape(fields[4], out var partitionName) || !TryUnescape(fields[5], out var terminalName)) return false;
        if (fields[6] != "0" && fields[6] != "1") return false;
        if (!TryNumber(fields[7], out var autoMax)) return false;
        var mode = FluidColorMode.Auto;
        int? rgb = null;
        if (fields[8] != "auto")
        {
            if (fields[8].Length != 6 || !int.TryParse(fields[8], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value) ||
                value.ToString("x6", CultureInfo.InvariantCulture) != fields[8]) return false;
            mode = FluidColorMode.Custom;
            rgb = value;
        }

        try
        {
            if (recipe.Distinct().Count() != recipe.Count) return false;
            slot = new FluidRuleSlot(id, recipe, conditions, partitionName!, terminalName!.Length == 0 ? null : terminalName,
                fields[6] == "1", autoMax, mode, rgb);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string FormatCondition(FluidCondition condition)
    {
        var kind = condition.Kind switch
        {
            FluidConditionKind.Contains => "c",
            FluidConditionKind.Above => "a",
            _ => "b",
        };
        return Escape(condition.Key.LiquidId) + ":" + kind + ":" + Number(condition.PartsPerMillion);
    }

    private static bool TryParseCondition(string text, out FluidCondition? condition)
    {
        condition = null;
        var parts = text.Split(':');
        if (parts.Length != 3 || !TryUnescape(parts[0], out var liquid) || string.IsNullOrWhiteSpace(liquid) ||
            !TryNumber(parts[2], out var ppm)) return false;
        FluidConditionKind kind;
        switch (parts[1])
        {
            case "c": kind = FluidConditionKind.Contains; break;
            case "a": kind = FluidConditionKind.Above; break;
            case "b": kind = FluidConditionKind.Below; break;
            default: return false;
        }

        try
        {
            condition = new FluidCondition(FluidKey.Of(liquid!), kind, ppm);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static bool TryNumber(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) &&
        value.ToString(CultureInfo.InvariantCulture) == text;

    private static string Escape(string text) => Uri.EscapeDataString(text);

    private static bool TryUnescape(string text, out string? value)
    {
        value = null;
        try
        {
            value = Uri.UnescapeDataString(text);
            return Escape(value) == text;
        }
        catch (UriFormatException)
        {
            return false;
        }
    }
}
