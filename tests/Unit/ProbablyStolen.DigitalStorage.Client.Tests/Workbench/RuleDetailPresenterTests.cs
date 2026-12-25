using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Workbench;

[TestFixture]
public sealed class RuleDetailPresenterTests
{
    private Page _page = null!;
    private RuleDraft _rule = null!;
    private RuleDetailPresenter _presenter = null!;

    [SetUp]
    public void SetUp()
    {
        _rule = new RuleDraft(PartitionRule.ForSample("r0", 0, new ItemKey("item.apple")), null) { Name = "Fruit" };
        _rule.SetTarget(_rule.AddCondition("heat").Id, PartitionValue.Of(10));
        _rule.SetTarget(_rule.AddCondition("heat").Id, PartitionValue.Of(10));
        _page = new Page { Detail = _rule };
        _presenter = new RuleDetailPresenter(_page, _page, _rule);
    }

    [Test]
    public void EditAfterRemovingAMiddleRow_ReachesTheRowItWasMeantFor()
    {
        var last = _rule.Rows[2].Id;

        _presenter.Remove(_rule.Rows[1].Id);
        _presenter.EditInput(last, "35", upper: false);

        Assert.That(_rule.Rows, Has.Count.EqualTo(2));
        Assert.That((_rule.Rows[1].Id, _rule.Rows[1].Target), Is.EqualTo((last, PartitionValue.Of(35))));
        Assert.That(_page.Renders, Is.EqualTo(2));
    }

    [Test]
    public void EqualConditions_AreEditedOneAtATime()
    {
        _presenter.SetOperator(_rule.Rows[2].Id, PartitionOperator.Gt);

        Assert.That(_rule.Rows.Skip(1).Select(row => row.Operator), Is.EqualTo(new[] { PartitionOperator.Eq, PartitionOperator.Gt }));
    }

    [Test]
    public void RowId_SurvivesAChangeOfFieldAndACopy_AndIsNeverReused()
    {
        var ids = Ids();
        _presenter.ChangeField(ids[1], "stolen");

        Assert.That(Ids(), Is.EqualTo(ids));
        var copy = _rule.Copy();
        Assert.That(copy.Rows.Select(row => row.Id), Is.EqualTo(ids));

        copy.Remove(ids[2]);
        Assert.That(ids, Does.Not.Contain(copy.AddCondition("heat").Id));
    }

    private static readonly (string Name, Action<RuleDetailPresenter, RowId> Edit)[] Edits =
    {
        ("edit", (presenter, id) => presenter.EditInput(id, "99", upper: false)),
        ("operator", (presenter, id) => presenter.SetOperator(id, PartitionOperator.Range)),
        ("field", (presenter, id) => presenter.ChangeField(id, "legality")),
        ("add", (presenter, _) => presenter.AddCondition("stolen")),
        ("remove", (presenter, id) => presenter.Remove(id)),
        ("rename", (presenter, _) => presenter.Rename("Other")),
    };

    [TestCaseSource(nameof(EditNames))]
    public void FailedSave_RestoresConditionsOrderAndIds(string name)
    {
        // An unfinished row must stay as unfinished as it was.
        _rule.EditInput(_rule.Rows[2].Id, "overflow");
        var ids = Ids();
        var before = Describe();
        _page.Result = RuleSaveResult.Failed("partition_failed");

        Edits.Single(edit => edit.Name == name).Edit(_presenter, ids[1]);

        Assert.That(Ids(), Is.EqualTo(ids));
        Assert.That(Describe(), Is.EqualTo(before));
        Assert.That(_rule.Rows[2].InputText(), Is.EqualTo("overflow"));
        Assert.That(_presenter.MessageKey, Is.EqualTo("partition_failed"));
        Assert.That((_page.Renders, _page.Rebuilds, _page.ScrolledTo), Is.EqualTo((1, 0, (RowId?)null)));

        _page.Result = RuleSaveResult.Saved;
        _presenter.EditInput(ids[1], "12", upper: false);
        Assert.That(_presenter.MessageKey, Is.Null);
        Assert.That(_rule.Rows[1].Target, Is.EqualTo(PartitionValue.Of(12)));
    }

    [Test]
    public void IncompleteRule_KeepsTheInput()
    {
        _page.Result = RuleSaveResult.Incomplete;

        _presenter.EditInput(_rule.Rows[1].Id, "abc", upper: false);

        Assert.That(_rule.Rows[1].InputText(), Is.EqualTo("abc"));
        Assert.That(_presenter.MessageKey, Is.Null);
        Assert.That(_page.Renders, Is.EqualTo(1));
    }

    [Test]
    public void AddedCondition_IsScrolledTo()
    {
        _presenter.AddCondition("stolen");

        Assert.That(_page.ScrolledTo, Is.EqualTo(_rule.Rows[3].Id));
    }

    [Test]
    public void SaveThatLeavesThePage_RebuildsIt()
    {
        _page.Saving = () => _page.Detail = null;

        _presenter.Remove(_rule.Rows[1].Id);

        Assert.That((_page.Renders, _page.Rebuilds), Is.EqualTo((0, 1)));
        _presenter.Remove(_rule.Rows[1].Id);
        Assert.That(_page.Saves, Is.EqualTo(1), "a page left behind edits nothing");
    }

    [Test]
    public void EditsThatChangeNothingOrNoLongerApply_AreNotSaved()
    {
        var removed = _rule.Rows[1].Id;
        _rule.Remove(removed);

        _presenter.EditInput(removed, "5", upper: false);
        _presenter.Rename("Fruit");
        _page.Editable = false;
        _presenter.AddCondition("heat");

        Assert.That((_page.Saves, _rule.Rows.Count), Is.EqualTo((0, 2)));
    }

    private static IEnumerable<string> EditNames() => Edits.Select(edit => edit.Name);

    private RowId[] Ids() => _rule.Rows.Select(row => row.Id).ToArray();

    private string Describe() => _rule.Name + "|" + string.Join("|", _rule.Rows.Select(row =>
        $"{row.Field.Id} {row.Operator} {row.InputText()} {row.InputText(upper: true)} {row.Validate()}"));

    private sealed class Page : IRuleDetailModel, IRuleDetailView
    {
        internal bool Editable = true;
        internal RuleSaveResult Result = RuleSaveResult.Saved;
        internal Action? Saving;
        internal int Saves;
        internal int Renders;
        internal int Rebuilds;
        internal RowId? ScrolledTo;

        public RuleDraft? Detail { get; set; }

        public bool CanEdit => Editable;

        public RuleSaveResult Save()
        {
            Saves++;
            Saving?.Invoke();
            return Result;
        }

        public void Render() => Renders++;

        public void ScrollTo(RowId id) => ScrolledTo = id;

        public void RebuildPage() => Rebuilds++;
    }
}
