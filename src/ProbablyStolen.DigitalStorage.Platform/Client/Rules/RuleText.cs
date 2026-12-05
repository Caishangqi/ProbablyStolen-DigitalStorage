using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Localization;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Rules;

/// <summary>Player-facing names of rule fields, values and summaries, shared by every page that shows rules.</summary>
internal sealed class RuleText
{
    private readonly ModText _text;

    internal RuleText(ModText text) => _text = text ?? throw new ArgumentNullException(nameof(text));

    internal string Get(string key, params object[] args) => _text.Get(key, args);

    internal string FieldName(PartitionField field) => field.Id.StartsWith(PartitionFieldRegistry.FeaturePrefix, StringComparison.Ordinal)
        ? _text.Get(field.NameKey, field.Id.Substring(PartitionFieldRegistry.FeaturePrefix.Length))
        : PartitionFieldRegistry.IsTag(field.Id)
            ? _text.Get(field.NameKey, field.Id.Substring(PartitionFieldRegistry.TagPrefix.Length))
            : _text.Get(field.NameKey);

    /// <summary>Gets how a complete condition reads in a list, such as "Stolen: no".</summary>
    internal string ConditionLabel(PartitionCondition condition)
    {
        var field = PartitionFieldRegistry.Find(condition.FieldId);
        if (field == null) return condition.FieldId;
        var value = field.Kind switch
        {
            PartitionFieldKind.Bool => _text.Get(condition.Operator == PartitionOperator.Is ? "partition_op_yes" : "partition_op_no"),
            PartitionFieldKind.Number => condition.Target?.Number.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            PartitionFieldKind.Enum => EnumText(field, condition.Target?.Text ?? string.Empty),
            PartitionFieldKind.TypeSet => condition.Target == null ? string.Empty : TypeNames(condition.Target),
            _ => condition.Target?.Text ?? string.Empty
        };
        return _text.Get("partition_condition_label", FieldName(field), value);
    }

    internal string EnumText(PartitionField field, string value) => _text.Get("partition_value_" + field.Id + "_" + value);

    internal string SampleText(PartitionField field, ItemAttributeSet? sample)
    {
        var value = sample?.Get(field.Id);
        if (value == null || !value.IsKnown) return string.Empty;
        return field.Kind switch
        {
            PartitionFieldKind.Bool => _text.Get(value.Flag ? "partition_op_yes" : "partition_op_no"),
            PartitionFieldKind.Number => value.Number.ToString(CultureInfo.InvariantCulture),
            PartitionFieldKind.TypeSet => string.Join(", ", value.Texts.Select(TypeName)),
            PartitionFieldKind.Enum => EnumText(field, value.Text ?? string.Empty),
            _ => value.Text ?? string.Empty
        };
    }

    internal string Summary(PartitionRule rule) => RuleSummary.Describe(rule, (key, args) => _text.Get(key, args),
        (field, value) => field.Kind switch
        {
            PartitionFieldKind.Enum => EnumText(field, value.Text ?? string.Empty),
            PartitionFieldKind.TypeSet => TypeNames(value),
            _ => value.ToString()
        });

    /// <summary>Gets the names of a type condition's types, joined as alternatives: "Weapon or Tool".</summary>
    internal string TypeNames(PartitionValue value) =>
        value.Texts.Select(TypeName).Aggregate((names, next) => _text.Get("partition_value_or", names, next));

    /// <summary>
    /// Gets a type's name as the game shows it (TypeHelper.GetTypeDisplayName reads <c>type_&lt;type&gt;</c> from the
    /// Mechanic table); a type without a translation, such as another mod's, shows its identifier.
    /// </summary>
    internal static string TypeName(string type)
    {
        try
        {
            return LocHelper.GetLocalizedMechanicOrDefault("type_" + type.ToLowerInvariant(), type);
        }
        catch
        {
            return type;
        }
    }

    /// <summary>
    /// Gets the selectable item types: the game's full type list (TypeHelper.ALL_TYPES_LIST), the sample's types and
    /// the chosen ones, ordered by displayed name. Types are free strings on items with no registry, so a type outside
    /// these sources stays reachable only through a sample that has it.
    /// </summary>
    internal static List<string> TypeChoices(IEnumerable<string> current, ItemAttributeSet? sample)
    {
        var types = new HashSet<string>(TypeHelper.ALL_TYPES_LIST, StringComparer.Ordinal);
        var known = sample?.Get(PartitionFieldRegistry.Type);
        if (known != null && known.IsKnown)
            foreach (var type in known.Texts) types.Add(type);
        types.UnionWith(current);
        return types.OrderBy(TypeName, StringComparer.CurrentCultureIgnoreCase).ThenBy(type => type, StringComparer.Ordinal).ToList();
    }
}
