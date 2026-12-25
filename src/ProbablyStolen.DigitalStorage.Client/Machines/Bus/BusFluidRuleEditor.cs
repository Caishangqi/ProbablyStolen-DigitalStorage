using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Workbench;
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
    private readonly FluidConditionRows _rows = new();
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

    /// <summary>Gets the stored conditions with their identifiers in this editor.</summary>
    public IReadOnlyList<FluidConditionRow> Rows => _rows.Read(Conditions);

    /// <summary>Gets why no batch can meet the conditions; empty when one can.</summary>
    public IReadOnlyList<FluidRuleIssue> Issues =>
        Conditions.Count == 0 ? Array.Empty<FluidRuleIssue>() : FluidRuleCheck.Issues(Conditions);

    // Stores the conditions of new rows. Returns the key of the reason when nothing was stored, or null.
    private string? Store(IReadOnlyList<FluidConditionRow> rows)
    {
        var refusal = Store(rows.Select(row => row.Condition).ToArray());
        if (refusal == null) _rows.Accept(rows);
        return refusal;
    }

    private string? Store(FluidCondition[] list)
    {
        if (list.Length == 0) return Rule == null ? null : "bus_fluid_rule_needs_condition";
        if (Rule is { } rule)
        {
            var edited = rule.WithConditions(list);
            return rule.Equals(edited) || _draft.ReplaceFluidRule(edited) ? null : "bus_save_failed";
        }

        return _draft.AddFluidRule(new BusFluidRule(_ruleId, 0, list, _newName), _origin).Status switch
        {
            DraftAddStatus.Added => null,
            DraftAddStatus.Full => "bus_list_full",
            _ => "bus_save_failed",
        };
    }

    /// <summary>Adds conditions after the present ones. Returns the key of the reason when nothing was stored, or null.</summary>
    public string? AddConditions(IEnumerable<FluidCondition> added)
    {
        if (added == null) throw new ArgumentNullException(nameof(added));
        _rows.Read(Conditions);
        return Store(_rows.Adding(added));
    }

    /// <summary>Replaces one condition.</summary>
    /// <exception cref="ArgumentOutOfRangeException">No condition has this identifier.</exception>
    public string? Replace(RowId id, FluidCondition condition)
    {
        if (condition == null) throw new ArgumentNullException(nameof(condition));
        _rows.Read(Conditions);
        return Store(_rows.Replacing(id, condition) ?? throw NoRow(id));
    }

    /// <summary>Removes one condition; the last one stays.</summary>
    /// <exception cref="ArgumentOutOfRangeException">No condition has this identifier.</exception>
    public string? Remove(RowId id)
    {
        _rows.Read(Conditions);
        return Store(_rows.Removing(id) ?? throw NoRow(id));
    }

    private static ArgumentOutOfRangeException NoRow(RowId id) => new(nameof(id), id, "No condition has this identifier.");

    /// <summary>
    /// Sets the rule's name; an empty name clears it. A new rule keeps the name until its first condition stores both.
    /// Returns whether the rule has that name now.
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

        var renamed = rule.WithName(trimmed);
        return rule.Equals(renamed) || _draft.ReplaceFluidRule(renamed);
    }
}
