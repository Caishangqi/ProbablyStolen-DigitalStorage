using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.AdvancedLogistics;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Client.Bus;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.AdvancedLogistics;

internal sealed class AdvancedLogisticsPlatform : IAdvancedLogisticsPlatform, IBusRuleExtension
{
    private readonly AdvancedLogisticsConfigStore _store;
    private readonly AdvancedLogisticsRuleChanges _ruleChanges;

    internal AdvancedLogisticsPlatform(AdvancedLogisticsConfigStore store, AdvancedLogisticsRuleChanges ruleChanges) =>
        (_store, _ruleChanges) = (store, ruleChanges);

    public void Register(TerminalRegistry registry) => AdvancedLogisticsFeature.Register(registry, this);

    public bool CanEditQuantities(TerminalContext context) =>
        context.Window is IOBusWindow window && EditableRuleId(window) != null;

    public void OpenQuantityRules(TerminalContext context)
    {
        if (context.Window is not IOBusWindow window || EditableRuleId(window) is not { } ruleId) return;
        var slotPage = window.CurrentScreen as IOBusSlotScreen;
        slotPage?.RememberSelectionOnReturn(ruleId);
        if (!window.PushScreen(new QuantityRulesScreen(window, _store, ruleId, window.Draft.EditsFluids))) slotPage?.RememberSelectionOnReturn(null);
    }

    public Func<string, string?>? RuleBadges(IOBusWindow window)
    {
        if (!AppliesTo(window)) return null;
        var config = _store.Read(window.Bus);
        return ruleId => config.TryGet(ruleId, out var node) ? QuantityRuleEditor.BadgeOf(node) : config.IsUnread(ruleId) ? "!" : null;
    }

    public bool SaveCopies(IOBusPart part, BusTags expected, BusConfig config, IReadOnlyList<(string Source, string Copy)> copies) =>
        _ruleChanges.SaveCopies(part, expected, config, copies);

    public void RulesSaved(GameItem bus, BusConfig config) => _ruleChanges.RulesSaved(bus, config);

    private static string? EditableRuleId(IOBusWindow window)
    {
        if (window.Draft is not { IsReadOnly: false, Editing: { } slot } || !AppliesTo(window)) return null;
        return window.CurrentScreen switch
        {
            IOBusSlotScreen page => page.SelectedRuleId,
            IOBusFluidRuleScreen page => page.StoredRuleId,
            IOBusRuleScreen { ItemRuleId: { } ruleId } when slot.ItemRules.Any(rule => rule.RuleId == ruleId) => ruleId,
            _ => null
        };
    }

    private static bool AppliesTo(IOBusWindow window) => window.Draft.Editing is { } slot &&
        QuantityRuleEditor.AppliesTo(slot) && AdvancedLogisticsPolicyProvider.IsInstalled(window.Bus);
}
