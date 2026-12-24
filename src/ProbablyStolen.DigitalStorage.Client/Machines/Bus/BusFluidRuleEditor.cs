using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Client.Machines.Bus;

/// <summary>
/// The page of one fluid rule of a bus slot. A new rule has no conditions and is not stored until it has one; the last
/// condition of a stored rule cannot be removed, because a rule without conditions would name every liquid.
/// </summary>
public sealed class BusFluidRuleEditor
{
    private readonly BusDraft _draft;
    private readonly string _ruleId;
    private readonly int _origin;
    private string? _newName;

    /// <summary>Opens a rule of the slot being edited, or a new one when no rule has this identifier.</summary>
    /// <param name="draft">The bus draft with the slot open.</param>
    /// <param name="ruleId">The rule's identifier.</param>
    /// <param name="origin">The grid cell a new rule goes to, or the nearest free one.</param>
    public BusFluidRuleEditor(BusDraft draft, string ruleId, int origin = 0)
    {
        _draft = draft ?? throw new ArgumentNullException(nameof(draft));
        _ruleId = ruleId ?? throw new ArgumentNullException(nameof(ruleId));
        _origin = origin;
    }

    /// <summary>Gets the rule's identifier.</summary>
    public string RuleId => _ruleId;

    /// <summary>Gets the stored rule, or null while a new one has no condition.</summary>
    public BusFluidRule? Rule => _draft.FluidRule(_ruleId);

    /// <summary>Gets the rule's name, or the one typed for a rule that is not stored yet.</summary>
    public string? Name => Rule is { } rule ? rule.Name : _newName;

    /// <summary>Gets the conditions as stored.</summary>
    public IReadOnlyList<FluidCondition> Conditions => Rule?.Conditions ?? Array.Empty<FluidCondition>();

    /// <summary>Gets why no batch can meet the conditions; empty when one can.</summary>
    public IReadOnlyList<FluidRuleIssue> Issues =>
        Conditions.Count == 0 ? Array.Empty<FluidRuleIssue>() : FluidRuleCheck.Issues(Conditions);

    /// <summary>
    /// Applies new conditions and stores them. Returns the key of the reason when nothing was stored, or null.
    /// </summary>
    public string? SetConditions(IEnumerable<FluidCondition> conditions)
    {
        var list = (conditions ?? throw new ArgumentNullException(nameof(conditions))).ToArray();
        if (list.Length == 0) return Rule == null ? null : "bus_fluid_rule_needs_condition";
        if (Rule is { } rule)
        {
            var edited = rule.WithConditions(list);
            return rule.Equals(edited) || _draft.ReplaceFluidRule(edited) ? null : "bus_save_failed";
        }

        return _draft.AddFluidRule(new BusFluidRule(_ruleId, 0, list, _newName), _origin).Status switch
        {
            Workbench.DraftAddStatus.Added => null,
            Workbench.DraftAddStatus.Full => "bus_list_full",
            _ => "bus_save_failed",
        };
    }

    /// <summary>Adds conditions after the present ones.</summary>
    public string? AddConditions(IEnumerable<FluidCondition> added) =>
        SetConditions(Conditions.Concat(added ?? throw new ArgumentNullException(nameof(added))));

    /// <summary>Replaces one condition.</summary>
    public string? Replace(int index, FluidCondition condition)
    {
        if (condition == null) throw new ArgumentNullException(nameof(condition));
        return SetConditions(Conditions.Select((current, at) => at == index ? condition : current));
    }

    /// <summary>Removes one condition; the last one stays.</summary>
    public string? Remove(int index) => SetConditions(Conditions.Where((_, at) => at != index));

    /// <summary>
    /// Sets the rule's name; an empty name clears it. A new rule keeps the name until its first condition stores both.
    /// Returns whether the name was taken.
    /// </summary>
    public bool SetName(string? name)
    {
        var trimmed = name?.Trim();
        if (trimmed?.Length > FluidRuleSlot.MaxNameLength) return false;
        if (Rule is not { } rule)
        {
            _newName = trimmed;
            return true;
        }

        return _draft.ReplaceFluidRule(rule.WithName(trimmed));
    }
}
