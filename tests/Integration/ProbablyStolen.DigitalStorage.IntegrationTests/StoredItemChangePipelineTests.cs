using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Identity;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
internal sealed class StoredItemChangePipelineTests
{
    private readonly Dictionary<GameItem, (GameItem Cell, GameItem Root)> _stored = new();
    private readonly List<Action> _scheduled = new();
    private readonly List<(GameItem Cell, GameItem Root)> _checked = new();
    private readonly List<int?> _previous = new();
    private readonly List<GameItem> _dropped = new();
    private readonly List<GameItem> _notified = new();
    private Func<GameItem, BasicCellHandler.RootUpdate> _update = _ => BasicCellHandler.RootUpdate.Unchanged;
    private bool _stillCounted = true;
    private int _announced;
    private StoredItemChangePipeline _pipeline = null!;
    private GameItem _cell = null!;
    private GameItem _root = null!;

    [SetUp]
    public void SetUp()
    {
        _stored.Clear();
        _scheduled.Clear();
        _checked.Clear();
        _previous.Clear();
        _dropped.Clear();
        _notified.Clear();
        _update = _ => BasicCellHandler.RootUpdate.Unchanged;
        _stillCounted = true;
        _announced = 0;
        _cell = new GameItem("cell");
        _root = Stored("bread");
        var reconciler = new StoredRootReconciler((_, _) => _stillCounted, (cell, root, counted) =>
        {
            _checked.Add((cell, root));
            _previous.Add(counted?.Units);
            return _update(root);
        }, _dropped.Add);
        _pipeline = new StoredItemChangePipeline(item => _stored.TryGetValue(item, out var located) ? located : null,
            () => false, _scheduled.Add, reconciler, _notified.Add, () => _announced++);
        StoredItemChangePipeline.Activate(_pipeline);
    }

    [TearDown]
    public void TearDown()
    {
        _pipeline.Close();
        VolatileFeatureRules.Reset();
    }

    [Test]
    public void Read_UndoesFeatureAndLoreChangesOfTheRoot()
    {
        var kept = Feature(_root, "quality", owner: 7);
        _root.shortDescription = "Short";
        var version = BasicCellHandler.Version(_cell);

        using (StoredItemReadScope.Read(_root))
        {
            Change(_root, item => item.itemFeatures.Add(new ItemFeature("price_line") { parentItemUniqueId = 7 }));
            Change(_root, item => item.itemFeatures.Remove(kept));
            Change(_root, item => item.shortDescription = "Short\nwrapped");
        }

        Assert.That(_root.itemFeatures, Is.EqualTo(new[] { kept }));
        Assert.That(kept.parentItemUniqueId, Is.EqualTo(7));
        Assert.That(_root.shortDescription, Is.EqualTo("Short"));
        Assert.That(_scheduled, Is.Empty);
        Assert.That(BasicCellHandler.Version(_cell), Is.EqualTo(version));
    }

    [Test]
    public void Read_RestoreThrows_MarksTheRootWhenTheReadEnds()
    {
        var version = BasicCellHandler.Version(_cell);
        using (StoredItemReadScope.Read(_root))
        {
            // A malformed feature makes restoring the captured feature list throw.
            Change(_root, item => item.itemFeatures.Add(null!));
            Assert.That(BasicCellHandler.Version(_cell), Is.EqualTo(version));
        }

        Assert.That(BasicCellHandler.Version(_cell), Is.Not.EqualTo(version));
        Assert.That(_scheduled, Has.Count.EqualTo(1));
        Assert.That(_checked, Is.Empty);
    }

    [Test]
    public void Read_UndoesRootChangesNoPatchReported()
    {
        _root.flavorText = "Flavor";

        using (StoredItemReadScope.Read(_root))
        {
            _root.flavorText = "Flavor\nwrapped";
            _root.itemFeatures.Add(new ItemFeature("unreported"));
        }

        Assert.That(_root.flavorText, Is.EqualTo("Flavor"));
        Assert.That(_root.itemFeatures, Is.Empty);
    }

    [Test]
    public void Read_LeavesVolatileFeaturesAsTheReadLeftThem()
    {
        VolatileFeatureRules.Publish(new VolatileFeatureRules(new[] { "prof.sell." }));
        var kept = Feature(_root, "quality");
        var oldLine = Feature(_root, "prof.sell.0");
        var added = new ItemFeature("added") { parentItemUniqueId = 3 };
        var newLine = new ItemFeature("prof.sell.1");

        using (StoredItemReadScope.Read(_root))
        {
            Change(_root, item => item.itemFeatures.Remove(oldLine));
            Change(_root, item => item.itemFeatures.Add(newLine));
            Change(_root, item => item.itemFeatures.Add(added));
        }

        Assert.That(_root.itemFeatures, Is.EqualTo(new[] { kept, newLine }));
        Assert.That(added.parentItemUniqueId, Is.EqualTo(-1));
    }

    [Test]
    public void Read_OnlyVolatileChanges_LeaveTheListAlone()
    {
        VolatileFeatureRules.Publish(new VolatileFeatureRules(new[] { "prof.sell." }));
        var kept = Feature(_root, "quality");
        var line = new ItemFeature("prof.sell.0");

        using (StoredItemReadScope.Read(_root)) Change(_root, item => item.itemFeatures.Insert(0, line));

        Assert.That(_root.itemFeatures, Is.EqualTo(new[] { line, kept }));
    }

    [Test]
    public void Read_UndoesChangesToItemsInsideTheRoot()
    {
        var child = Inside(_root, "crumb");
        child.shortDescription = "Crumb";

        using (StoredItemReadScope.Read(_root)) Change(child, item => item.shortDescription = "Crumb\nwrapped");

        Assert.That(child.shortDescription, Is.EqualTo("Crumb"));
    }

    [Test]
    public void Read_TagChange_ChecksTheRootAfterTheRead()
    {
        using (StoredItemReadScope.Read(_root))
        {
            StoredItemChangePipeline.Report(_root, restorable: false);
            Assert.That(_scheduled, Is.Empty);
        }

        RunScheduled();
        Assert.That(_checked, Is.EqualTo(new[] { (_cell, _root) }));
    }

    [Test]
    public void Read_OfTheSameRootInsideARead_LeavesRestoringToTheOuterRead()
    {
        _root.shortDescription = "Short";

        using (StoredItemReadScope.Read(_root))
        {
            using (StoredItemReadScope.Read(_root)) Change(_root, item => item.shortDescription = "Inner");
            Assert.That(_root.shortDescription, Is.EqualTo("Inner"));
        }

        Assert.That(_root.shortDescription, Is.EqualTo("Short"));
    }

    [Test]
    public void Read_OfAnItemNotStored_ChangesNothing()
    {
        var loose = new GameItem("loose") { shortDescription = "Loose" };

        using (StoredItemReadScope.Read(loose)) Change(loose, item => item.shortDescription = "Changed");

        Assert.That(loose.shortDescription, Is.EqualTo("Changed"));
        Assert.That(_scheduled, Is.Empty);
    }

    [Test]
    public void Report_MovesTheVersionAtOnceAndChecksOnTheNextTurn()
    {
        var version = BasicCellHandler.Version(_cell);

        StoredItemChangePipeline.Report(_root, restorable: true);

        Assert.That(BasicCellHandler.Version(_cell), Is.Not.EqualTo(version));
        Assert.That(_checked, Is.Empty, "A report never reads the item.");
        RunScheduled();
        Assert.That(_checked, Is.EqualTo(new[] { (_cell, _root) }));
        Assert.That(_previous, Is.EqualTo(new int?[] { null }));
    }

    [Test]
    public void Report_ManyTimes_ChecksEachRootOnceAndAnnouncesOnlyUpdatedCells()
    {
        var other = Stored("cheese");
        _update = root => ReferenceEquals(root, other) ? BasicCellHandler.RootUpdate.Updated : BasicCellHandler.RootUpdate.Unchanged;

        StoredItemChangePipeline.Report(_root, restorable: true);
        StoredItemChangePipeline.Report(other, restorable: true);
        StoredItemChangePipeline.Report(_root, restorable: false);

        Assert.That(_scheduled, Has.Count.EqualTo(1));
        RunScheduled();
        Assert.That(_checked.Count(entry => ReferenceEquals(entry.Root, _root)), Is.EqualTo(1));
        Assert.That(_dropped, Is.Empty, "Updated slots keep the contents.");
        Assert.That(_notified, Is.EqualTo(new[] { _cell }));
        Assert.That(_announced, Is.EqualTo(1));
    }

    [Test]
    public void Report_WithNoSlotChange_AnnouncesNothing()
    {
        StoredItemChangePipeline.Report(_root, restorable: false);
        RunScheduled();

        Assert.That(_notified, Is.Empty);
        Assert.That(_announced, Is.Zero);
    }

    [Test]
    public void ReportUnitCount_KeepsTheCountBeforeTheFirstChangeOfTheBatch()
    {
        StoredItemChangePipeline.Report(_root, restorable: false);
        StoredItemChangePipeline.ReportUnitCount(_root, previousUnits: 3);
        StoredItemChangePipeline.ReportUnitCount(_root, previousUnits: 5);
        RunScheduled();

        Assert.That(_previous, Is.EqualTo(new int?[] { 3 }));
    }

    [Test]
    public void ReportUnitCount_OfAnItemInsideARoot_ChecksTheRootTypeOnly()
    {
        var child = Inside(_root, "crumb");

        StoredItemChangePipeline.ReportUnitCount(child, previousUnits: 4);
        RunScheduled();

        Assert.That(_checked, Is.EqualTo(new[] { (_cell, _root) }));
        Assert.That(_previous, Is.EqualTo(new int?[] { null }));
    }

    [Test]
    public void ReportUnitCount_DuringARead_ReportsTheCountWhenTheReadEnds()
    {
        _root.unitCount = 2;
        using (StoredItemReadScope.Read(_root))
        {
            _root.unitCount = 6;
            StoredItemChangePipeline.ReportUnitCount(_root, previousUnits: 2);
            Assert.That(_scheduled, Is.Empty);
        }

        RunScheduled();
        Assert.That(_root.unitCount, Is.EqualTo(6), "A read does not undo a count.");
        Assert.That(_previous, Is.EqualTo(new int?[] { 2 }));
    }

    [Test]
    public void Read_CountChangedWithoutAReport_IsStillChecked()
    {
        _root.unitCount = 2;
        using (StoredItemReadScope.Read(_root)) _root.unitCount = 1;

        RunScheduled();
        Assert.That(_previous, Is.EqualTo(new int?[] { 2 }));
    }

    [Test]
    public void Reconcile_CountNoLongerHeldByTheContents_DropsTheCellWithoutUpdatingSlots()
    {
        _stillCounted = false;
        StoredItemChangePipeline.Report(_root, restorable: false);
        StoredItemChangePipeline.ReportUnitCount(_root, previousUnits: 3);
        RunScheduled();

        Assert.That(_checked, Is.Empty);
        Assert.That(_dropped, Is.EqualTo(new[] { _cell }));
        Assert.That(_notified, Is.EqualTo(new[] { _cell }));
    }

    [Test]
    public void Reconcile_TypeChangeWithoutACount_DoesNotAskWhetherTheCountHolds()
    {
        _stillCounted = false;
        StoredItemChangePipeline.Report(_root, restorable: false);
        RunScheduled();

        Assert.That(_checked, Is.EqualTo(new[] { (_cell, _root) }));
        Assert.That(_dropped, Is.Empty);
    }

    [Test]
    public void Read_CountChangedInsideThisModsMove_IsLeftToTheMove()
    {
        _root.unitCount = 2;
        using (StoredItemChangePipeline.Silence())
        using (StoredItemReadScope.Read(_root))
            _root.unitCount = 1;

        Assert.That(_scheduled, Is.Empty);
    }

    [Test]
    public void Report_ForAnItemNotStored_IsIgnored()
    {
        StoredItemChangePipeline.Report(new GameItem("loose"), restorable: true);
        StoredItemChangePipeline.ReportUnitCount(new GameItem("loose"), previousUnits: 1);

        Assert.That(_scheduled, Is.Empty);
    }

    [Test]
    public void EnsureCurrent_ChecksOnlyThatCellAndNotifiesOnTheNextTurn()
    {
        var otherCell = new GameItem("other_cell");
        var otherRoot = new GameItem("cheese");
        _stored[otherRoot] = (otherCell, otherRoot);
        _update = _ => BasicCellHandler.RootUpdate.Updated;
        StoredItemChangePipeline.Report(_root, restorable: false);
        StoredItemChangePipeline.Report(otherRoot, restorable: false);

        StoredItemChangePipeline.EnsureCurrent(_cell);

        Assert.That(_checked, Is.EqualTo(new[] { (_cell, _root) }));
        Assert.That(_notified, Is.Empty, "Listeners never run inside the read that asked.");
        RunScheduled();
        Assert.That(_notified, Is.EquivalentTo(new[] { _cell, otherCell }));
        Assert.That(_announced, Is.EqualTo(1));
    }

    [Test]
    public void EnsureCurrent_WithNothingPending_ReadsNothing()
    {
        StoredItemChangePipeline.EnsureCurrent(_cell);

        Assert.That(_checked, Is.Empty);
        Assert.That(_scheduled, Is.Empty);
    }

    [Test]
    public void ReportDuringACheck_WaitsForTheNextCheck()
    {
        var reported = false;
        _update = root =>
        {
            if (!reported)
            {
                reported = true;
                StoredItemChangePipeline.Report(root, restorable: false);
            }

            return BasicCellHandler.RootUpdate.Unchanged;
        };
        StoredItemChangePipeline.Report(_root, restorable: false);

        StoredItemChangePipeline.EnsureCurrent(_cell);
        Assert.That(_checked, Has.Count.EqualTo(1));

        StoredItemChangePipeline.EnsureCurrent(_cell);
        Assert.That(_checked, Has.Count.EqualTo(2), "The report made during the first check was kept.");
    }

    [Test]
    public void ReconcileAll_ChecksEveryCellAndNotifiesAtOnce()
    {
        _update = _ => BasicCellHandler.RootUpdate.Updated;
        StoredItemChangePipeline.Report(_root, restorable: false);

        StoredItemChangePipeline.ReconcileAll();

        Assert.That(_notified, Is.EqualTo(new[] { _cell }));
        Assert.That(_announced, Is.EqualTo(1));
        RunScheduled();
        Assert.That(_announced, Is.EqualTo(1));
    }

    [Test]
    public void Check_ThatFails_DropsOnlyThatCellsContents()
    {
        var otherCell = new GameItem("other_cell");
        var otherRoot = new GameItem("cheese");
        _stored[otherRoot] = (otherCell, otherRoot);
        _update = root => ReferenceEquals(root, _root)
            ? BasicCellHandler.RootUpdate.Failed
            : BasicCellHandler.RootUpdate.Updated;
        StoredItemChangePipeline.Report(_root, restorable: false);
        StoredItemChangePipeline.Report(otherRoot, restorable: false);

        RunScheduled();

        Assert.That(_dropped, Is.EqualTo(new[] { _cell }));
        Assert.That(_notified, Is.EquivalentTo(new[] { _cell, otherCell }));
    }

    [Test]
    public void Check_ThatThrows_DropsTheCellAndStillChecksTheOthers()
    {
        var otherCell = new GameItem("other_cell");
        var otherRoot = new GameItem("cheese");
        _stored[otherRoot] = (otherCell, otherRoot);
        _update = root => ReferenceEquals(root, _root)
            ? throw new InvalidOperationException("unreadable")
            : BasicCellHandler.RootUpdate.Updated;
        StoredItemChangePipeline.Report(_root, restorable: true);
        StoredItemChangePipeline.Report(otherRoot, restorable: true);

        RunScheduled();

        Assert.That(_dropped, Is.EqualTo(new[] { _cell }));
        Assert.That(_checked, Does.Contain((otherCell, otherRoot)));
    }

    [Test]
    public void OnGameLoading_ForgetsPendingRoots()
    {
        StoredItemChangePipeline.Report(_root, restorable: false);

        _pipeline.OnGameLoading();
        RunScheduled();

        Assert.That(_checked, Is.Empty);
    }

    [Test]
    public void Silence_IgnoresChangesUntilDisposed()
    {
        using (StoredItemChangePipeline.Silence()) StoredItemChangePipeline.Report(_root, restorable: false);
        Assert.That(_scheduled, Is.Empty);

        StoredItemChangePipeline.Report(_root, restorable: false);
        Assert.That(_scheduled, Has.Count.EqualTo(1));
    }

    [Test]
    public void Closed_IgnoresChangesReadsAndScheduledChecks()
    {
        StoredItemChangePipeline.Report(_root, restorable: false);
        _pipeline.Close();
        _root.shortDescription = "Short";

        using (StoredItemReadScope.Read(_root)) _root.shortDescription = "Changed";
        StoredItemChangePipeline.Report(_root, restorable: true);
        RunScheduled();

        Assert.That(_root.shortDescription, Is.EqualTo("Changed"));
        Assert.That(_checked, Is.Empty);
    }

    [Test]
    public void EnumTagTouched_ThenValidated_ReportsTheRootOnce()
    {
        EnumTagChangeSignal.TagTouched(_root.state);
        EnumTagChangeSignal.ShapeStateValidated(_root);
        RunScheduled();
        Assert.That(_checked, Is.EqualTo(new[] { (_cell, _root) }));

        EnumTagChangeSignal.ShapeStateValidated(_root);
        Assert.That(_scheduled, Is.Empty);
    }

    [Test]
    public void ShapeStateValidated_WithoutAnEnumTag_IsIgnored()
    {
        EnumTagChangeSignal.ShapeStateValidated(_root);

        Assert.That(_scheduled, Is.Empty);
    }

    [Test]
    public void EnumTagTouched_OnAnotherTagSet_DoesNotReportTheValidatedItem()
    {
        EnumTagChangeSignal.TagTouched(_root.modifiedState);
        EnumTagChangeSignal.TagTouched(new GameItem("loose").state);
        EnumTagChangeSignal.ShapeStateValidated(_root);

        Assert.That(_scheduled, Is.Empty);
    }

    [Test]
    public void EnumTagTouched_InsideARead_ChecksTheRootAfterTheRead()
    {
        using (StoredItemReadScope.Read(_root))
        {
            EnumTagChangeSignal.TagTouched(_root.state);
            EnumTagChangeSignal.ShapeStateValidated(_root);
            Assert.That(_scheduled, Is.Empty);
        }

        RunScheduled();
        Assert.That(_checked, Is.EqualTo(new[] { (_cell, _root) }));
    }

    [Test]
    public void EnumTagTouched_WhileSilencedOrInactive_IsIgnored()
    {
        using (StoredItemChangePipeline.Silence()) EnumTagChangeSignal.TagTouched(_root.state);
        EnumTagChangeSignal.ShapeStateValidated(_root);
        Assert.That(_scheduled, Is.Empty);

        EnumTagChangeSignal.TagTouched(_root.state);
        StoredItemChangePipeline.Activate(null);
        EnumTagChangeSignal.ShapeStateValidated(_root);
        Assert.That(_scheduled, Is.Empty);
    }

    private GameItem Stored(string id)
    {
        var item = new GameItem(id);
        _stored[item] = (_cell, item);
        return item;
    }

    private GameItem Inside(GameItem root, string id)
    {
        var item = new GameItem(id);
        _stored[item] = (_stored[root].Cell, root);
        return item;
    }

    private static ItemFeature Feature(GameItem item, string id, int owner = 0)
    {
        var feature = new ItemFeature(id) { parentItemUniqueId = owner };
        item.itemFeatures.Add(feature);
        return feature;
    }

    // Reports a change the way the patches do: before and after the native member runs.
    private static void Change(GameItem item, Action<GameItem> change)
    {
        StoredItemReadScope.Changing(item);
        change(item);
        StoredItemChangePipeline.Report(item, restorable: true);
    }

    private void RunScheduled()
    {
        while (_scheduled.Count > 0)
        {
            var actions = _scheduled.ToArray();
            _scheduled.Clear();
            foreach (var action in actions) action();
        }
    }
}
