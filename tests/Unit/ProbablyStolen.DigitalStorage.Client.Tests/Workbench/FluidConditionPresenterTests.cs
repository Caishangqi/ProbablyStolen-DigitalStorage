using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Partition;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Workbench;

/// <summary>The fluid condition list over both of its editors: a cell's rule slot and a bus rule.</summary>
[TestFixture(true)]
[TestFixture(false)]
public sealed class FluidConditionPresenterTests
{
    private static readonly FluidKey Water = FluidKey.Of("water");
    private static readonly FluidKey Alcohol = FluidKey.Of("alcohol");
    private static readonly FluidKey Salt = FluidKey.Of("salt");
    private readonly bool _bus;
    private Page _page = null!;
    private FluidConditionPresenter _presenter = null!;

    public FluidConditionPresenterTests(bool bus) => _bus = bus;

    [SetUp]
    public void SetUp()
    {
        _page = _bus ? new BusPage() : new CellPage();
        _page.Add(new[] { Present(Water), Present(Alcohol), Present(Alcohol) });
        _presenter = new FluidConditionPresenter(_page, _page);
    }

    [Test]
    public void EditAfterRemovingAMiddleRow_ReachesTheRowItWasMeantFor()
    {
        var last = _page.Rows[2].Id;

        _presenter.Remove(_page.Rows[1].Id);
        _presenter.SetLiquid(last, Salt);

        Assert.That(Shown(), Is.EqualTo(new[] { Present(Water), Present(Salt) }));
        Assert.That(_page.Rows[1].Id, Is.EqualTo(last));
        Assert.That((_page.Renders, _page.Rebuilds), Is.EqualTo((2, 0)));
    }

    [Test]
    public void EqualConditions_AreEditedOneAtATime()
    {
        var ids = Ids();
        _presenter.SetOperator(ids[2], PartitionOperator.Ge);
        _presenter.SetBound(ids[2], 300_000, upper: false);

        Assert.That(Shown(), Is.EqualTo(new[] { Present(Water), Present(Alcohol), new FluidCondition(Alcohol, PartitionOperator.Ge, 300_000) }));
        Assert.That(Ids(), Is.EqualTo(ids));
    }

    [TestCase("edit")]
    [TestCase("add")]
    [TestCase("remove")]
    public void FailedSave_RestoresConditionsOrderAndIds(string edit)
    {
        var ids = Ids();
        var before = Shown();
        _page.RefuseSaves = true;

        if (edit == "edit") _presenter.SetLiquid(ids[1], Salt);
        else if (edit == "add") _presenter.Add(new[] { Present(Salt) });
        else _presenter.Remove(ids[1]);

        Assert.That(Shown(), Is.EqualTo(before));
        Assert.That(Ids(), Is.EqualTo(ids));
        Assert.That(_presenter.State.Rows.Select(row => row.Id), Is.EqualTo(ids));
        Assert.That((_page.Renders, _page.Rebuilds, _page.ScrolledTo), Is.EqualTo((1, 0, (RowId?)null)));

        _page.RefuseSaves = false;
        _presenter.SetLiquid(ids[1], Salt);
        Assert.That(_page.Rows[1].Condition, Is.EqualTo(Present(Salt)));
    }

    [Test]
    public void AddedConditions_GetNewIdsAndTheLastIsScrolledTo()
    {
        var ids = Ids();
        _presenter.Remove(ids[2]);
        _presenter.Add(new[] { Present(Salt), Present(Water) });

        Assert.That(Ids().Take(2), Is.EqualTo(ids.Take(2)));
        Assert.That(Ids().Skip(2).Intersect(ids), Is.Empty);
        Assert.That(_page.ScrolledTo, Is.EqualTo(_page.Rows[3].Id));
    }

    [Test]
    public void ChangeFromElsewhere_GetsNewIdsAndRebuildsThePageInsteadOfEditing()
    {
        var ids = Ids();
        _page.ChangeElsewhere(new[] { Present(Salt), Present(Water) });

        _presenter.SetLiquid(ids[0], Alcohol);

        Assert.That(Shown(), Is.EqualTo(new[] { Present(Salt), Present(Water) }));
        Assert.That(Ids().Intersect(ids), Is.Empty);
        Assert.That((_page.Renders, _page.Rebuilds), Is.EqualTo((0, 1)));
    }

    [Test]
    public void InputThatGivesNoCondition_IsRefusedAndTheStoredValueShownAgain()
    {
        var id = _page.Rows[1].Id;
        _presenter.SetOperator(id, PartitionOperator.Range);
        var stored = _page.Rows[1].Condition;

        _presenter.SetBound(id, null, upper: true);
        _presenter.SetBound(id, FluidCondition.Million + 1, upper: true);

        Assert.That(_page.Refused, Is.EqualTo(new[] { FluidConditionPresenter.InvalidKey, FluidConditionPresenter.InvalidKey }));
        Assert.That(_page.Rows[1].Condition, Is.EqualTo(stored));
        Assert.That(_page.Renders, Is.EqualTo(3));
    }

    [Test]
    public void NewOperator_KeepsTheBoundsThatStillMeanSomething()
    {
        var id = _page.Rows[0].Id;
        FluidCondition Current() => _page.Rows[0].Condition;

        _presenter.SetOperator(id, PartitionOperator.Range);
        Assert.That(Current(), Is.EqualTo(new FluidCondition(Water, PartitionOperator.Range, 0, FluidCondition.Million)));
        _presenter.SetBound(id, 200_000, upper: false);
        _presenter.SetBound(id, 600_000, upper: true);
        _presenter.SetOperator(id, PartitionOperator.Le);
        Assert.That(Current(), Is.EqualTo(new FluidCondition(Water, PartitionOperator.Le, 600_000)));
        _presenter.SetOperator(id, PartitionOperator.Contains);
        Assert.That(Current(), Is.EqualTo(Present(Water)));
    }

    [Test]
    public void ReadOnlyPage_TakesNoEdits()
    {
        _page.Editable = false;

        _presenter.Remove(_page.Rows[0].Id);
        _presenter.Add(new[] { Present(Salt) });

        Assert.That(Shown(), Has.Length.EqualTo(3));
        Assert.That(_page.Renders, Is.Zero);
    }

    private static FluidCondition Present(FluidKey key) => new(key, PartitionOperator.Contains);

    private FluidCondition[] Shown() => _page.Rows.Select(row => row.Condition).ToArray();

    private RowId[] Ids() => _page.Rows.Select(row => row.Id).ToArray();

    private abstract class Page : IFluidConditionModel, IFluidConditionView
    {
        internal readonly List<string> Refused = new();
        internal bool Editable = true;
        internal bool RefuseSaves;
        internal int Renders;
        internal int Rebuilds;
        internal RowId? ScrolledTo;

        public abstract IReadOnlyList<FluidConditionRow> Rows { get; }

        public FluidMixture? Sample => null;

        public IReadOnlyList<FluidRuleIssue> Issues => Array.Empty<FluidRuleIssue>();

        public bool CanEdit => Editable;

        public abstract bool Add(IReadOnlyList<FluidCondition> conditions);

        public abstract bool Replace(RowId id, FluidCondition condition);

        public abstract bool Remove(RowId id);

        internal abstract void ChangeElsewhere(IReadOnlyList<FluidCondition> conditions);

        public void Refuse(string messageKey) => Refused.Add(messageKey);

        public void Render(FluidConditionState state) => Renders++;

        public void ScrollTo(RowId id) => ScrolledTo = id;

        public void RebuildPage() => Rebuilds++;
    }

    private sealed class CellPage : Page
    {
        private readonly FluidPartitionEditor _editor = new(FluidPartitionConfig.Empty(9), _ => FluidMixture.Empty, key => key.LiquidId, 9);

        internal CellPage()
        {
            _editor.AddSample(FluidMixture.Of(new[] { new KeyValuePair<FluidKey, long>(Water, 1) }), 0, out _);
            _editor.Select(0);
            _editor.RemoveCondition(_editor.Rows[0].Id);
        }

        public override IReadOnlyList<FluidConditionRow> Rows => _editor.Rows;

        public override bool Add(IReadOnlyList<FluidCondition> conditions) => Commit(() => _editor.AddConditions(conditions));

        public override bool Replace(RowId id, FluidCondition condition) => Commit(() => _editor.ReplaceCondition(id, condition));

        public override bool Remove(RowId id) => Commit(() => _editor.RemoveCondition(id));

        internal override void ChangeElsewhere(IReadOnlyList<FluidCondition> conditions)
        {
            // The cell editor is the only writer of its rules, so the change is made behind the presenter's back.
            _editor.AddConditions(conditions);
            foreach (var row in _editor.Rows.Take(_editor.Rows.Count - conditions.Count).ToArray()) _editor.RemoveCondition(row.Id);
        }

        private bool Commit(Func<FluidEditorOutcome> edit) => _editor.TryCommitEdit(() => edit() == FluidEditorOutcome.Done, _ => !RefuseSaves);
    }

    private sealed class BusPage : Page
    {
        private readonly BusDraft _draft;
        private readonly BusFluidRuleEditor _editor;

        internal BusPage()
        {
            var next = 0;
            _draft = new BusDraft(IOBusKind.Import, BusConfig.Empty, false, () => new[] { (0, 0, 0) }, () => "id" + next++, (_, _) => !RefuseSaves);
            _draft.Open(0);
            _draft.SetTarget(BusTargetKey.Container(7), "bottle", BusSlotContent.Fluids);
            _editor = new BusFluidRuleEditor(_draft, "rule");
        }

        public override IReadOnlyList<FluidConditionRow> Rows => _editor.Rows;

        public override bool Add(IReadOnlyList<FluidCondition> conditions) => _editor.AddConditions(conditions) == null;

        public override bool Replace(RowId id, FluidCondition condition) => _editor.Replace(id, condition) == null;

        public override bool Remove(RowId id) => _editor.Remove(id) == null;

        internal override void ChangeElsewhere(IReadOnlyList<FluidCondition> conditions) =>
            _draft.ReplaceFluidRule(_editor.Rule!.WithConditions(conditions));
    }
}
