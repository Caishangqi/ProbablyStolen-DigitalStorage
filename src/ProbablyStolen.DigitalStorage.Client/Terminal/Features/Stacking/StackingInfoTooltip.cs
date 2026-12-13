using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Tooltips;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Stacking;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Stacking;

/// <summary>
/// Explains a merged slot in its own panel: how many entries it merges and which ignore rules act on them. Only field
/// names are listed, never values the player could not see on the items.
/// </summary>
public sealed class StackingInfoTooltip : ITooltipStage, ISelectionTooltipStage
{
    /// <summary>The contributor id.</summary>
    public const string ContributorId = "stacking_info";

    /// <summary>The panel id.</summary>
    public const string PanelId = "stacking";

    /// <summary>The title key.</summary>
    public const string TitleKey = "stacking_info_title";

    /// <summary>The entry count key.</summary>
    public const string KindsKey = "stacking_info_kinds";

    /// <summary>The caption of the item rule rows acting on the group.</summary>
    public const string ItemRulesKey = "stacking_info_item_rules";

    /// <summary>The caption of the global rows acting on the group.</summary>
    public const string GlobalRulesKey = "stacking_info_global_rules";

    /// <summary>The line telling that the item's own rule is off, so only global rows act.</summary>
    public const string ItemRuleOffKey = "stacking_info_item_off";

    /// <summary>The key of a difference the item rule matches although a global row ignores it.</summary>
    public const string SelectionOverriddenKey = "stacking_info_difference_overridden";

    /// <summary>The key of one rule line; formatted with the field name.</summary>
    public const string RuleKey = "stacking_info_rule";

    /// <summary>The selected groups line.</summary>
    public const string SelectionKey = "stacking_info_selection";

    /// <summary>The unavailable diagnostic line.</summary>
    public const string SelectionUnavailableKey = "stacking_info_selection_unavailable";

    /// <summary>The line used when selected entries have no classifiable difference.</summary>
    public const string SelectionUnknownKey = "stacking_info_selection_unknown";

    /// <summary>The key of one selected difference line.</summary>
    public const string SelectionDifferenceKey = "stacking_info_difference";

    /// <summary>The line for a difference in unexposed or disabled features while the advanced option is off.</summary>
    public const string SelectionHiddenFeatureKey = "stacking_info_hidden_feature";

    /// <summary>The key of a raw tag that cannot be added as a rule.</summary>
    public const string SelectionTagUnavailableKey = "stacking_info_tag_unavailable";

    /// <summary>The caption above the identity parts that no rule can ignore.</summary>
    public const string SelectionUnknownPartsKey = "stacking_info_selection_unknown_parts";

    /// <summary>The prefix of one identity part's name; an <see cref="ItemIdentityPart"/> code follows it.</summary>
    public const string IdentityPartKeyPrefix = "stacking_info_identity_";

    /// <summary>The key of an unreadable item state with its reason; formatted with the reason codes.</summary>
    public const string UnreadableReasonKey = "stacking_info_identity_unreadable_reason";

    /// <summary>The key of the count of identity lines left out.</summary>
    public const string IdentityMoreKey = "stacking_info_identity_more";

    private const int MaxIdentityLines = 5;
    private readonly IItemIdentityDiagnostics _identities;

    /// <summary>Creates the contributor.</summary>
    /// <param name="identities">Tells why an entry's identity could not be read.</param>
    public StackingInfoTooltip(IItemIdentityDiagnostics identities) =>
        _identities = identities ?? throw new ArgumentNullException(nameof(identities));

    /// <summary>
    /// Gets the panel after the storage view's hint panel: the game's tooltip text colors, set apart by a purple
    /// border.
    /// </summary>
    public static TooltipPanelDefinition Panel { get; } = new(PanelId, 10, 0xC3A6FF, expandToContent: true);

    /// <inheritdoc />
    public int Order => 0;

    /// <inheritdoc />
    public bool IsActive(TerminalContext context) => StackingModule.IsInstalled(context);

    /// <inheritdoc />
    public void Contribute(DisplayEntry entry, TerminalContext context, EntryAttributes attributes, EntryTooltipSink sink)
    {
        if (!entry.IsMixed || entry.Representative.Key is not ItemKey) return;
        var config = StackingProjector.StoreOf(context.FeatureData).Effective();
        sink.Title(PanelId, TitleKey);
        sink.Label(PanelId, KindsKey, entry.Members.Count);
        if (config == null) return;
        var members = entry.Members.Select(member => (member.Item, new StackingAttributes(attributes.For(member.Key)))).ToArray();
        var fields = StackingProjection.AppliedIgnoredFields(members, config);
        if (fields.Count == 0) return;
        var itemId = entry.Representative.Item.Identifier;
        var own = fields.Where(field => config.IsItemField(itemId, field.Id)).ToArray();
        var global = fields.Where(field => !config.IsItemField(itemId, field.Id)).ToArray();
        Group(sink, ItemRulesKey, own);
        if (global.Length > 0 && config.Find(itemId) is { Enabled: false }) sink.Label(PanelId, ItemRuleOffKey);
        Group(sink, GlobalRulesKey, global);
    }

    // Every window shares this stage; a window letting it go leaves nothing to release.
    void IDisposable.Dispose()
    {
    }

    private static void Group(EntryTooltipSink sink, string captionKey, IReadOnlyList<StackingField> fields)
    {
        if (fields.Count == 0) return;
        sink.Label(PanelId, captionKey);
        foreach (var field in fields) sink.Body(PanelId, RuleKey, FieldName(field));
    }

    /// <inheritdoc />
    public void ContributeSelection(DisplayEntry entry, IReadOnlyList<DisplayEntry> selection,
        TerminalContext context, EntryAttributes attributes, EntryTooltipSink sink)
    {
        if (!IsActive(context) || selection.Count < 2 || entry.Representative.Key is not ItemKey) return;
        var identifier = entry.Representative.Item.Identifier;
        var groups = selection.Where(group => group.Representative.Item.Identifier == identifier)
            .GroupBy(group => group.Id, StringComparer.Ordinal).Select(group => group.First()).ToArray();
        if (groups.Length < 2 || groups.All(group => group.Id != entry.Id)) return;

        if (!entry.IsMixed) sink.Title(PanelId, TitleKey);
        var config = StackingProjector.StoreOf(context.FeatureData).Effective();
        if (config == null)
        {
            sink.Label(PanelId, SelectionUnavailableKey);
            return;
        }

        sink.Label(PanelId, SelectionKey, groups.Length);
        var members = groups.Select(group => group.Representative.Item)
            .Select(key => (key, new StackingAttributes(attributes.For(key)))).ToArray();
        var differences = StackingProjection.CollectDifferences(members, config);
        if (differences.Count == 0)
        {
            sink.Body(PanelId, SelectionUnknownKey);
            return;
        }

        foreach (var fieldId in differences)
        {
            if (fieldId == StackingFieldCatalog.ItemIdentity) continue;
            var field = StackingFieldCatalog.Find(fieldId);
            var name = field == null
                ? UnknownField(fieldId)
                : FieldName(field);
            // Explains why a global add can leave the slots apart: the item's own rule matches what the global row ignores.
            var overridden = config.Find(identifier) is { Enabled: true } item && item.ModeOf(fieldId) == StackingMode.Match &&
                config.FindGlobal(fieldId) is { Enabled: true, Mode: StackingMode.Ignore };
            sink.Body(PanelId, overridden ? SelectionOverriddenKey : SelectionDifferenceKey, name);
        }

        if (differences.Contains(StackingFieldCatalog.ItemIdentity))
            IdentityLines(sink, members.Select(member => member.key).ToArray());
    }

    private void IdentityLines(EntryTooltipSink sink, IReadOnlyList<ItemKey> keys)
    {
        var lines = new List<object>();
        foreach (var part in StackingProjection.IdentityParts(keys))
        {
            if (part != ItemIdentityPart.Unreadable)
            {
                lines.Add(new LocalizedText(IdentityPartKeyPrefix + part));
                continue;
            }

            var reasons = keys.Select(key => _identities.FallbackOf(key)).Where(reason => reason != null)
                .Select(reason => Describe(reason!)).Distinct(StringComparer.Ordinal).ToArray();
            if (reasons.Length == 0) lines.Add(new LocalizedText(IdentityPartKeyPrefix + part));
            foreach (var reason in reasons)
                lines.Add(new LocalizedText(UnreadableReasonKey, TooltipLiteralText.ForRichText(reason)));
        }

        if (lines.Count == 0)
        {
            sink.Body(PanelId, SelectionDifferenceKey, new LocalizedText(SelectionUnknownKey));
            return;
        }

        sink.Body(PanelId, SelectionUnknownPartsKey);
        foreach (var line in lines.Take(MaxIdentityLines)) sink.Body(PanelId, SelectionDifferenceKey, line);
        if (lines.Count > MaxIdentityLines) sink.Body(PanelId, IdentityMoreKey, lines.Count - MaxIdentityLines);
    }

    private static string Describe(ItemIdentityFallback reason) =>
        reason.Rule != null ? reason.Failure + ": " + reason.Rule + " @ " + reason.At
        : reason.At != null ? reason.Failure + " @ " + reason.At
        : reason.Failure;

    private static object FieldName(StackingField field)
    {
        if (field.TagKey != null) return TooltipLiteralText.ForRichText(field.TagKey);
        if (field.FeatureId != null) return new LocalizedText(field.NameKey, TooltipLiteralText.ForRichText(field.FeatureId));
        return new LocalizedText(field.NameKey);
    }

    private static LocalizedText UnknownField(string fieldId)
    {
        if (fieldId == StackingFieldCatalog.HiddenFeature) return new LocalizedText(SelectionHiddenFeatureKey);
        if (fieldId.StartsWith(StackingFieldCatalog.TagPrefix, StringComparison.Ordinal))
            return new LocalizedText(SelectionTagUnavailableKey,
                TooltipLiteralText.ForRichText(fieldId.Substring(StackingFieldCatalog.TagPrefix.Length)));
        return new LocalizedText(SelectionUnknownKey);
    }
}
