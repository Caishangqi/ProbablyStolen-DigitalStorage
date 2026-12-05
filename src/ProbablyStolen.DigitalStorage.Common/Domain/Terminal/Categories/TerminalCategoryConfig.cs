using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;

/// <summary>
/// The player's categories of one terminal item, in creation order. Edits return a new configuration.
/// </summary>
public sealed class TerminalCategoryConfig
{
    /// <summary>The most custom categories a terminal holds.</summary>
    public const int MaxCategories = 64;

    /// <summary>The most rule cards one category holds.</summary>
    public const int MaxRulesPerCategory = 32;

    /// <summary>The longest category name.</summary>
    public const int MaxNameLength = 32;

    private const string IdPrefix = "c";

    /// <summary>Creates a configuration; ids must be unique custom ids and the limits must hold.</summary>
    public TerminalCategoryConfig(IEnumerable<TerminalCategory> categories)
    {
        var list = (categories ?? throw new ArgumentNullException(nameof(categories))).ToList();
        if (list.Any(category => category == null || category.Kind != TerminalCategoryKind.Custom || !category.IsAvailable))
            throw new ArgumentException("Only custom categories are saved.", nameof(categories));
        if (list.Count > MaxCategories) throw new ArgumentException("Too many categories.", nameof(categories));
        if (list.Select(category => category.Id).Distinct(StringComparer.Ordinal).Count() != list.Count)
            throw new ArgumentException("Category ids must be unique.", nameof(categories));
        if (list.Any(category => !IsValidName(category.Name) || category.Rules.Count > MaxRulesPerCategory))
            throw new ArgumentException("A category breaks a limit.", nameof(categories));
        Categories = list.AsReadOnly();
    }

    /// <summary>Gets a configuration without categories.</summary>
    public static TerminalCategoryConfig Empty { get; } = new(Array.Empty<TerminalCategory>());

    /// <summary>Gets the custom categories in creation order.</summary>
    public IReadOnlyList<TerminalCategory> Categories { get; }

    /// <summary>Gets whether another category fits.</summary>
    public bool CanAdd => Categories.Count < MaxCategories;

    /// <summary>Gets whether a name may be saved: not blank, no control characters, at most <see cref="MaxNameLength"/>.</summary>
    public static bool IsValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name!.Length <= MaxNameLength && !name.Any(char.IsControl);

    /// <summary>Gets whether rules may be saved in one category: within the limit and each rule valid.</summary>
    public static bool AreValidRules(IReadOnlyList<PartitionRule>? rules) =>
        rules != null && rules.Count <= MaxRulesPerCategory &&
        new PartitionConfig(PartitionMode.Whitelist, rules).Validate().Count == 0;

    /// <summary>Gets a category by id, or null.</summary>
    public TerminalCategory? Find(string id) => Categories.FirstOrDefault(category => category.Id == id);

    /// <summary>Gets the id of the next new category: one past the highest number in use.</summary>
    public string NextId()
    {
        var highest = 0;
        foreach (var category in Categories)
        {
            if (TryNumber(category.Id, out var number)) highest = Math.Max(highest, number);
        }

        return IdPrefix + (highest + 1).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Gets the smallest positive number whose formatted name is not taken.</summary>
    public static int NextDefaultNumber(IEnumerable<string?> names, Func<int, string> format)
    {
        if (names == null) throw new ArgumentNullException(nameof(names));
        if (format == null) throw new ArgumentNullException(nameof(format));
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (name != null) taken.Add(name);
        }

        var number = 1;
        while (taken.Contains(format(number))) number++;
        return number;
    }

    /// <summary>Adds an empty category at the end.</summary>
    public TerminalCategoryConfig Add(string name, int color, out TerminalCategory created)
    {
        if (!CanAdd) throw new InvalidOperationException("No category can be added.");
        created = TerminalCategory.Custom(NextId(), RequireName(name), color, Array.Empty<PartitionRule>());
        return new TerminalCategoryConfig(Categories.Append(created));
    }

    /// <summary>Renames a category.</summary>
    public TerminalCategoryConfig Rename(string id, string name)
    {
        var category = Editable(id);
        return Replace(id, TerminalCategory.Custom(id, RequireName(name), category.Color!.Value, category.Rules));
    }

    /// <summary>Changes the color of a category.</summary>
    public TerminalCategoryConfig Recolor(string id, int color)
    {
        var category = Editable(id);
        return Replace(id, TerminalCategory.Custom(id, category.Name!, color, category.Rules));
    }

    /// <summary>Removes a category.</summary>
    public TerminalCategoryConfig Remove(string id)
    {
        Editable(id);
        return new TerminalCategoryConfig(Categories.Where(category => category.Id != id));
    }

    /// <summary>Replaces the rules of a category.</summary>
    public TerminalCategoryConfig WithRules(string id, IReadOnlyList<PartitionRule> rules)
    {
        var category = Editable(id);
        if (!AreValidRules(rules)) throw new ArgumentException("The rules cannot be saved.", nameof(rules));
        return Replace(id, TerminalCategory.Custom(id, category.Name!, category.Color!.Value, rules));
    }

    internal static bool TryNumber(string id, out int number)
    {
        number = 0;
        return id.Length > IdPrefix.Length && id.StartsWith(IdPrefix, StringComparison.Ordinal) &&
               int.TryParse(id.Substring(IdPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out number) &&
               number > 0 && id.Substring(IdPrefix.Length) == number.ToString(CultureInfo.InvariantCulture);
    }

    private TerminalCategory Editable(string id)
    {
        return Find(id) ?? throw new ArgumentException("Unknown category.", nameof(id));
    }

    private TerminalCategoryConfig Replace(string id, TerminalCategory category) =>
        new(Categories.Select(current => current.Id == id ? category : current));

    private static string RequireName(string name) =>
        IsValidName(name) ? name : throw new ArgumentException("The name cannot be saved.", nameof(name));
}
