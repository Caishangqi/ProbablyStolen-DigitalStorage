using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;

/// <summary>The outcome of reading a terminal's category tag.</summary>
public enum TerminalCategoryReadStatus
{
    /// <summary>The text was read; rule cards that could not be used are left out.</summary>
    Ok,

    /// <summary>No categories are stored.</summary>
    Missing,

    /// <summary>The text cannot be read; it is kept as it is and custom categories are unavailable.</summary>
    Unreadable
}

/// <summary>A read configuration, or why it could not be read.</summary>
public sealed class TerminalCategoryReadResult
{
    private TerminalCategoryReadResult(TerminalCategoryReadStatus status, TerminalCategoryConfig? config, string? raw,
        string? reason, int droppedRules)
    {
        Status = status;
        Config = config;
        Raw = raw;
        Reason = reason;
        DroppedRules = droppedRules;
    }

    /// <summary>Gets the status.</summary>
    public TerminalCategoryReadStatus Status { get; }

    /// <summary>Gets the configuration, empty when missing, or null when unreadable.</summary>
    public TerminalCategoryConfig? Config { get; }

    /// <summary>Gets the unreadable text, kept so it is never overwritten by accident.</summary>
    public string? Raw { get; }

    /// <summary>Gets a short, data-free reason for diagnostics when the text cannot be read.</summary>
    public string? Reason { get; }

    /// <summary>
    /// Gets how many stored rule cards could not be used and are left out of <see cref="Config"/>; the next save stores
    /// the categories without them.
    /// </summary>
    public int DroppedRules { get; }

    internal static TerminalCategoryReadResult Ok(TerminalCategoryConfig config, int droppedRules) =>
        new(TerminalCategoryReadStatus.Ok, config, null, null, droppedRules);

    internal static TerminalCategoryReadResult Missing() =>
        new(TerminalCategoryReadStatus.Missing, TerminalCategoryConfig.Empty, null, null, 0);

    internal static TerminalCategoryReadResult Unreadable(string raw, string reason) =>
        new(TerminalCategoryReadStatus.Unreadable, null, raw, reason, 0);
}

/// <summary>
/// Encodes the custom categories stored on a terminal item. The first line is <c>categories</c>, a tab and the format
/// version; each category follows as <c>category</c>, id, Base64 name, color as six hex digits <c>RRGGBB</c> and Base64
/// rule text separated by tabs, the rule text in the partition rule format.
/// </summary>
public static class TerminalCategoryCodec
{
    /// <summary>The longest text accepted.</summary>
    public const int MaxLength = 16384;

    private const string Header = "categories\t1";
    private const string HeaderPrefix = "categories\t";
    private const string CategoryPrefix = "category";
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>Encodes a configuration, or returns false when it is longer than <see cref="MaxLength"/>.</summary>
    public static bool TryEncode(TerminalCategoryConfig config, out string text)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        var builder = new StringBuilder(Header);
        foreach (var category in config.Categories)
        {
            var rules = PartitionRuleCodec.Encode(category.Rules);
            builder.Append('\n').Append(CategoryPrefix).Append('\t').Append(category.Id).Append('\t')
                .Append(EncodeText(category.Name!)).Append('\t')
                .Append(category.Color!.Value.ToString("X6", CultureInfo.InvariantCulture)).Append('\t')
                .Append(EncodeText(rules));
        }

        text = builder.ToString();
        return text.Length <= MaxLength;
    }

    /// <summary>Reads a tag. A rule card that cannot be used is dropped and its category keeps the others.</summary>
    public static TerminalCategoryReadResult Decode(string? text)
    {
        if (string.IsNullOrEmpty(text)) return TerminalCategoryReadResult.Missing();
        if (text!.Length > MaxLength) return TerminalCategoryReadResult.Unreadable(text, "too_long");
        var lines = text.Split('\n');
        if (lines[0] != Header)
        {
            return TerminalCategoryReadResult.Unreadable(text,
                lines[0].StartsWith(HeaderPrefix, StringComparison.Ordinal) ? "unknown_version" : "bad_header");
        }

        if (lines.Length - 1 > TerminalCategoryConfig.MaxCategories)
            return TerminalCategoryReadResult.Unreadable(text, "too_many");

        var categories = new List<TerminalCategory>(lines.Length - 1);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var dropped = 0;
        for (var index = 1; index < lines.Length; index++)
        {
            var parts = lines[index].Split('\t');
            if (parts.Length != 5 || parts[0] != CategoryPrefix) return TerminalCategoryReadResult.Unreadable(text, "bad_line");
            var id = parts[1];
            if (!TerminalCategoryConfig.TryNumber(id, out _)) return TerminalCategoryReadResult.Unreadable(text, "bad_id");
            if (!ids.Add(id)) return TerminalCategoryReadResult.Unreadable(text, "duplicate_id");
            var name = DecodeText(parts[2]);
            if (!TerminalCategoryConfig.IsValidName(name)) return TerminalCategoryReadResult.Unreadable(text, "bad_name");
            if (!TryColor(parts[3], out var color)) return TerminalCategoryReadResult.Unreadable(text, "bad_color");
            var ruleText = DecodeText(parts[4]);
            if (ruleText == null) return TerminalCategoryReadResult.Unreadable(text, "bad_rules");
            // A card that cannot be used is dropped and the category keeps the rest; cards past the limit go too.
            var rules = PartitionRuleCodec.DecodeReadable(ruleText, out var droppedHere);
            var kept = rules.Take(TerminalCategoryConfig.MaxRulesPerCategory).ToArray();
            dropped += droppedHere + rules.Count - kept.Length;
            categories.Add(TerminalCategory.Custom(id, name!, color, kept));
        }

        return TerminalCategoryReadResult.Ok(new TerminalCategoryConfig(categories), dropped);
    }

    // Exactly six hex digits, so every color has one spelling and a rewrite never changes the text.
    private static bool TryColor(string token, out int color)
    {
        color = 0;
        return token.Length == 6 && token.All(Uri.IsHexDigit) && token == token.ToUpperInvariant() &&
               int.TryParse(token, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out color);
    }

    private static string EncodeText(string value) => Convert.ToBase64String(Utf8.GetBytes(value));

    private static string? DecodeText(string token)
    {
        try
        {
            return Utf8.GetString(Convert.FromBase64String(token));
        }
        catch (Exception error) when (error is FormatException or DecoderFallbackException)
        {
            return null;
        }
    }
}
