using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;

/// <summary>Whether a category comes with the game's item types or was made by the player.</summary>
public enum TerminalCategoryKind
{
    /// <summary>One native item type; it cannot be edited.</summary>
    BuiltIn,

    /// <summary>Named and edited by the player and saved on the terminal item.</summary>
    Custom
}

/// <summary>
/// A named set of partition rules the category column lists. An item belongs to a category when one of its rules
/// certainly matches; rules that cannot read an attribute never make an item belong.
/// </summary>
public sealed class TerminalCategory
{
    /// <summary>The prefix of a built-in category id; the native type constant follows it.</summary>
    public const string BuiltInPrefix = "type:";

    /// <summary>The largest color value: <c>0xRRGGBB</c>.</summary>
    public const int MaxColor = 0xFFFFFF;

    private TerminalCategory(string id, TerminalCategoryKind kind, string? name, string? type, int? color,
        IReadOnlyList<PartitionRule> rules, bool isAvailable)
    {
        Id = id;
        Kind = kind;
        Name = name;
        Type = type;
        Color = color;
        Rules = rules;
        IsAvailable = isAvailable;
    }

    /// <summary>Gets the id: <c>type:&lt;TYPE&gt;</c> for a built-in category, <c>c&lt;n&gt;</c> for a custom one.</summary>
    public string Id { get; }

    /// <summary>Gets where the category comes from.</summary>
    public TerminalCategoryKind Kind { get; }

    /// <summary>Gets the player's name of a custom category; null for a built-in one, whose name follows its type.</summary>
    public string? Name { get; }

    /// <summary>Gets the native type constant of a built-in category; null for a custom one.</summary>
    public string? Type { get; }

    /// <summary>
    /// Gets the player's color of a custom category as <c>0xRRGGBB</c>; null for a built-in one, which shows the native
    /// color of its type.
    /// </summary>
    public int? Color { get; }

    /// <summary>Gets the rules, combined with OR.</summary>
    public IReadOnlyList<PartitionRule> Rules { get; }

    /// <summary>
    /// Gets whether the category can be selected; only the row that stands for unreadable stored categories cannot,
    /// and it matches nothing.
    /// </summary>
    public bool IsAvailable { get; }

    /// <summary>Creates the category of one native item type: a single rule whose type set contains it.</summary>
    public static TerminalCategory BuiltIn(string type)
    {
        if (string.IsNullOrWhiteSpace(type)) throw new ArgumentException("A type is required.", nameof(type));
        var rule = new PartitionRule(BuiltInPrefix + type, 0, null, null, new[]
        {
            new PartitionCondition(PartitionFieldRegistry.Type, PartitionOperator.Contains, PartitionValue.Of(type))
        });
        return new TerminalCategory(BuiltInPrefix + type, TerminalCategoryKind.BuiltIn, null, type, null, new[] { rule }, true);
    }

    /// <summary>Creates a readable custom category.</summary>
    public static TerminalCategory Custom(string id, string name, int color, IEnumerable<PartitionRule> rules)
    {
        var list = (rules ?? throw new ArgumentNullException(nameof(rules))).ToList();
        if (list.Any(rule => rule == null)) throw new ArgumentException("A rule cannot be null.", nameof(rules));
        return new TerminalCategory(RequireCustomId(id), TerminalCategoryKind.Custom, RequireName(name), null,
            RequireColor(color), list.AsReadOnly(), true);
    }

    /// <summary>Creates the row that stands for stored categories that cannot be read: it matches nothing.</summary>
    public static TerminalCategory Unreadable(string id, string name, int color) =>
        new(RequireCustomId(id), TerminalCategoryKind.Custom, RequireName(name), null, RequireColor(color),
            Array.Empty<PartitionRule>(), false);

    /// <summary>Gets whether a value is a color a category can keep.</summary>
    public static bool IsValidColor(int color) => color is >= 0 and <= MaxColor;

    private static int RequireColor(int color) =>
        IsValidColor(color) ? color : throw new ArgumentOutOfRangeException(nameof(color), "A color is 0xRRGGBB.");

    private static string RequireCustomId(string id) => string.IsNullOrWhiteSpace(id) || id.StartsWith(BuiltInPrefix, StringComparison.Ordinal)
        ? throw new ArgumentException("A custom category needs its own id.", nameof(id)) : id;

    private static string RequireName(string name) =>
        string.IsNullOrWhiteSpace(name) ? throw new ArgumentException("A category name is required.", nameof(name)) : name;
}
