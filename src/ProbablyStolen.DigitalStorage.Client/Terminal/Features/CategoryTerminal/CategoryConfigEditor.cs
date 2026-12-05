using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Stacking;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;

/// <summary>
/// The edits the category pages offer. Every edit saves the whole configuration at once; when saving fails, the
/// configuration read before stays in effect and <see cref="MessageKey"/> names the reason.
/// </summary>
public sealed class CategoryConfigEditor
{
    /// <summary>Shown after an edit was saved.</summary>
    public const string SavedKey = "category_config_saved";

    /// <summary>Shown while the stored categories cannot be read, so nothing can be edited.</summary>
    public const string ReadOnlyKey = "category_config_read_only";

    /// <summary>Shown when the configuration would be too long to store.</summary>
    public const string TooLargeKey = "category_config_too_large";

    /// <summary>Shown when the terminal refused the write.</summary>
    public const string WriteFailedKey = "category_config_write_failed";

    /// <summary>Shown when a name is blank, too long or holds control characters.</summary>
    public const string InvalidNameKey = "category_config_invalid_name";

    /// <summary>Shown when a color is not written as #RGB or #RRGGBB.</summary>
    public const string InvalidColorKey = "category_config_invalid_color";

    /// <summary>Shown when no further category or rule fits.</summary>
    public const string LimitKey = "category_config_limit";

    /// <summary>Shown when a category was deleted.</summary>
    public const string DeletedKey = "category_config_deleted";

    /// <summary>The format of a new category's name; the argument is the smallest free number.</summary>
    public const string DefaultNameKey = "category_default_name";

    private const string RuleIdPrefix = "r";
    private readonly CategoryConfigStore _store;

    /// <summary>Creates an editor over a terminal's stored categories.</summary>
    public CategoryConfigEditor(CategoryConfigStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>Gets the key of the message about the last edit, or null before any edit.</summary>
    public string? MessageKey { get; private set; }

    /// <summary>Gets the stored configuration, or null when it cannot be read.</summary>
    public TerminalCategoryConfig? Config => _store.Read().Config;

    /// <summary>Gets whether anything can be edited.</summary>
    public bool IsEditable => Config != null;

    /// <summary>Gets how many stored rule cards could not be used and were left out when the categories were read.</summary>
    public int DroppedRules => _store.Read().DroppedRules;

    /// <summary>Gets a category by id, or null.</summary>
    public TerminalCategory? Find(string id) => Config?.Find(id);

    /// <summary>
    /// Adds a category named with the first free default name and colored with the next preset, so neighbours differ.
    /// Returns its id, or null when nothing was saved.
    /// </summary>
    /// <param name="defaultName">Formats the default name for a number.</param>
    public string? Add(Func<int, string> defaultName)
    {
        if (defaultName == null) throw new ArgumentNullException(nameof(defaultName));
        TerminalCategory? created = null;
        var saved = Commit(config =>
        {
            if (!config.CanAdd) return Refuse(LimitKey);
            var number = TerminalCategoryConfig.NextDefaultNumber(config.Categories.Select(category => category.Name), defaultName);
            var name = defaultName(number);
            if (!TerminalCategoryConfig.IsValidName(name)) return Refuse(InvalidNameKey);
            var color = StackingMarker.Presets[config.Categories.Count % StackingMarker.Presets.Count].Rgb;
            return config.Add(name, color, out created);
        });
        return saved ? created?.Id : null;
    }

    /// <summary>Renames a category; an invalid or unchanged name saves nothing.</summary>
    public bool Rename(string id, string? name)
    {
        var trimmed = name?.Trim();
        return Commit(config =>
        {
            var category = config.Find(id);
            if (category == null || category.Name == trimmed) return null;
            return TerminalCategoryConfig.IsValidName(trimmed) ? config.Rename(id, trimmed!) : Refuse(InvalidNameKey);
        });
    }

    /// <summary>Changes the color of a category from text such as <c>#4CD964</c>; an unchanged color saves nothing.</summary>
    public bool SetColor(string id, string? text)
    {
        if (!StackingMarker.TryParse(text, out var marker))
        {
            MessageKey = InvalidColorKey;
            return false;
        }

        return Commit(config =>
        {
            var category = config.Find(id);
            return category == null || category.Color == marker.Rgb ? null : config.Recolor(id, marker.Rgb);
        });
    }

    /// <summary>Deletes a category.</summary>
    public bool Remove(string id) =>
        Commit(config => config.Find(id) == null ? null : config.Remove(id), DeletedKey);

    /// <summary>Gets a new empty rule for a category, with a fresh id and position; it is saved once it is valid.</summary>
    public PartitionRule? NewRule(string categoryId)
    {
        var category = Find(categoryId);
        if (category == null || !IsEditable) return null;
        if (category.Rules.Count >= TerminalCategoryConfig.MaxRulesPerCategory)
        {
            MessageKey = LimitKey;
            return null;
        }

        var number = category.Rules.Select(rule => RuleNumber(rule.RuleId)).DefaultIfEmpty(0).Max() + 1;
        var slot = category.Rules.Select(rule => rule.Slot).DefaultIfEmpty(-1).Max() + 1;
        return new PartitionRule(RuleIdPrefix + number.ToString(CultureInfo.InvariantCulture), slot, null, null,
            Array.Empty<PartitionCondition>());
    }

    /// <summary>Adds a rule to a category, or replaces the rule with the same id.</summary>
    public bool SaveRule(string categoryId, PartitionRule rule)
    {
        if (rule == null) throw new ArgumentNullException(nameof(rule));
        return Commit(config =>
        {
            var category = config.Find(categoryId);
            if (category == null) return null;
            var rules = category.Rules.Any(existing => existing.RuleId == rule.RuleId)
                ? category.Rules.Select(existing => existing.RuleId == rule.RuleId ? rule : existing).ToArray()
                : category.Rules.Append(rule).ToArray();
            if (rules.Length > TerminalCategoryConfig.MaxRulesPerCategory) return Refuse(LimitKey);
            return TerminalCategoryConfig.AreValidRules(rules) ? config.WithRules(categoryId, rules) : null;
        });
    }

    /// <summary>Deletes a rule of a category.</summary>
    public bool RemoveRule(string categoryId, string ruleId) => Commit(config =>
    {
        var category = config.Find(categoryId);
        if (category == null || category.Rules.All(rule => rule.RuleId != ruleId)) return null;
        return config.WithRules(categoryId, category.Rules.Where(rule => rule.RuleId != ruleId).ToArray());
    });

    // A refused edit names its reason through the message and saves nothing.
    private TerminalCategoryConfig? Refuse(string key)
    {
        MessageKey = key;
        return null;
    }

    private bool Commit(Func<TerminalCategoryConfig, TerminalCategoryConfig?> edit, string savedKey = SavedKey)
    {
        var config = Config;
        if (config == null)
        {
            MessageKey = ReadOnlyKey;
            return false;
        }

        var before = MessageKey;
        MessageKey = null;
        var candidate = edit(config);
        if (candidate == null)
        {
            MessageKey ??= before;
            return false;
        }

        var result = _store.TryCommit(candidate);
        MessageKey = result switch
        {
            CategoryCommitResult.Saved => savedKey,
            CategoryCommitResult.TooLarge => TooLargeKey,
            CategoryCommitResult.Refused => ReadOnlyKey,
            _ => WriteFailedKey
        };
        return result == CategoryCommitResult.Saved;
    }

    private static int RuleNumber(string id) =>
        id.StartsWith(RuleIdPrefix, StringComparison.Ordinal) &&
        int.TryParse(id.Substring(RuleIdPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : 0;
}
