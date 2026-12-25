using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Workbench;

/// <summary>The item rule a page edits.</summary>
public interface IRuleDetailModel
{
    /// <summary>Gets the rule being edited, or null after a save that left the page.</summary>
    RuleDraft? Detail { get; }

    /// <summary>Gets whether the page is shown and may change its rule.</summary>
    bool CanEdit { get; }

    /// <summary>Stores the edited rule when it is complete and differs from the stored one.</summary>
    RuleSaveResult Save();
}

/// <summary>The controls of an item rule.</summary>
public interface IRuleDetailView
{
    /// <summary>Shows the rule, keeping the controls of rows that stay.</summary>
    void Render();

    /// <summary>Scrolls just far enough to show a condition.</summary>
    void ScrollTo(RowId id);

    /// <summary>Rebuilds the whole page, as after a save that left it.</summary>
    void RebuildPage();
}

/// <summary>
/// Applies the edits of an item rule. A rule that is not complete yet keeps its input and is saved once it is; an edit
/// that cannot be saved is undone.
/// </summary>
public sealed class RuleDetailPresenter
{
    private readonly IRuleDetailModel _model;
    private readonly IRuleDetailView _view;

    /// <summary>Connects the rule of a page with its controls.</summary>
    public RuleDetailPresenter(IRuleDetailModel model, IRuleDetailView view, RuleDraft rule)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _view = view ?? throw new ArgumentNullException(nameof(view));
        Rule = rule ?? throw new ArgumentNullException(nameof(rule));
    }

    /// <summary>Gets the rule being edited.</summary>
    public RuleDraft Rule { get; }

    /// <summary>Gets the key of the last failed save, or null.</summary>
    public string? MessageKey { get; private set; }

    /// <summary>Gets whether edits are taken now.</summary>
    public bool CanEdit => _model.CanEdit && ReferenceEquals(_model.Detail, Rule);

    /// <summary>Gets a condition while edits are taken, or null when its row is gone.</summary>
    public ConditionRow? Find(RowId id) => CanEdit ? Rule.Find(id) : null;

    /// <summary>Renames the rule; empty clears the name.</summary>
    public void Rename(string? name)
    {
        if (string.Equals(name ?? string.Empty, Rule.Name ?? string.Empty, StringComparison.Ordinal)) return;
        Edit(() => Rule.Name = name);
    }

    /// <summary>Adds a condition for a field and shows it.</summary>
    public void AddCondition(string fieldId)
    {
        if (Edit(() => Rule.AddCondition(fieldId))) ShowLast();
    }

    /// <summary>Adds the conditions the rule does not have yet and shows the last of them.</summary>
    public void AddConditions(IReadOnlyList<PartitionCondition> conditions)
    {
        if (conditions == null) throw new ArgumentNullException(nameof(conditions));
        if (conditions.Count > 0 && Edit(() => Rule.AddConditions(conditions))) ShowLast();
    }

    /// <summary>Switches a condition to another field.</summary>
    public void ChangeField(RowId id, string fieldId) => EditRow(id, () => Rule.ChangeField(id, fieldId));

    /// <summary>Compares another way.</summary>
    public void SetOperator(RowId id, PartitionOperator op) => EditRow(id, () => Rule.SetOperator(id, op));

    /// <summary>Sets a chosen value; null clears it.</summary>
    public void SetTarget(RowId id, PartitionValue? value) => EditRow(id, () => Rule.SetTarget(id, value));

    /// <summary>Takes a typed value, or one bound of a range.</summary>
    public void EditInput(RowId id, string text, bool upper) => EditRow(id, () => Rule.EditInput(id, text, upper));

    /// <summary>Removes a condition.</summary>
    public void Remove(RowId id) => EditRow(id, () => Rule.Remove(id));

    private void EditRow(RowId id, Action edit)
    {
        if (Find(id) != null) Edit(edit);
    }

    // Returns whether the edit stands.
    private bool Edit(Action edit)
    {
        if (!CanEdit) return false;
        var before = Rule.Copy();
        edit();
        var result = _model.Save();
        if (!ReferenceEquals(_model.Detail, Rule))
        {
            _view.RebuildPage();
            return false;
        }

        var failed = result.Status == RuleSaveStatus.Failed;
        if (failed) Rule.Restore(before);
        MessageKey = result.MessageKey;
        // A save can close the page, whose controls are gone then.
        if (!CanEdit) return false;
        _view.Render();
        return !failed;
    }

    private void ShowLast()
    {
        if (Rule.Rows.Count > 0) _view.ScrollTo(Rule.Rows[Rule.Rows.Count - 1].Id);
    }
}
