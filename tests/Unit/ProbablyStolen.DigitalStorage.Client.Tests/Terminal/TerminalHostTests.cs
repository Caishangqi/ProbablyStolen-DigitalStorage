using ProbablyStolen.DigitalStorage.Api.Client;
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.TerminalStyle;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Partition;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using static ProbablyStolen.DigitalStorage.Client.Tests.Terminal.TerminalFixtures;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

[TestFixture]
public sealed class TerminalHostTests
{
    private readonly List<string> _log = new();
    private MemoryStore _store = null!;
    private RecordingHostView _view = null!;
    private TerminalHost _host = null!;
    private bool _testAvailable;

    [SetUp]
    public void Build()
    {
        _log.Clear();
        _testAvailable = true;
        _store = new MemoryStore();
        _view = new RecordingHostView();
        var registry = Registry(log: _log.Add);
        registry.AddTerminal(Storage());
        registry.AddTerminal(View("test", 1, _ => _testAvailable));
        registry.AddAction(TerminalFixtures.Action("first", scope: UiActionScope.Screen("first")));
        registry.AddAction(TerminalFixtures.Action("second", scope: UiActionScope.Screen("second")));
        var layoutPage = UiActionScope.Screen("layout.page");
        registry.AddAction(Group("layout", scope: layoutPage));
        registry.AddAction(TerminalFixtures.Action("grouped", target: InGroup("layout"), scope: layoutPage));
        registry.AddSetting(ShadeSetting(), 0, UiActionPlacement.Rail(TerminalRailSide.Left), UiActionScope.AllViews);
        registry.Freeze();
        var handler = new UniversalTerminalHandler(registry, _store, _log.Add);
        var docks = new UiDockModel(registry, handler, _log.Add);
        _host = new TerminalHost(registry, handler, docks, _view, Array.Empty<string>, () => false, _log.Add, Window);
    }

    [Test]
    public void RefreshLayout_FitsCurrentStackBeforeSavingAndPreservesDockAndState()
    {
        _host.Open();
        var screen = new TestScreen("layout.page");
        _host.PushScreen(screen);
        var previous = _view.Published;

        _host.Docks.Press(TerminalRailSide.Left, _host.Context, "test:layout", false);
        var openFlyout = _host.Docks.OpenFlyout!;
        _view.BeforeLayoutSave = () => Assert.That(_view.Published!.Context.ViewSize, Is.EqualTo(TerminalSize.Full));
        var saved = 0;

        Assert.That(_host.RefreshLayout(TerminalSize.Full, UiMetricsSnapshot.Default, () => saved++), Is.True);

        Assert.That(saved, Is.EqualTo(1));
        Assert.That(_host.TopScreen, Is.SameAs(screen));
        Assert.That(_view.Published, Is.Not.SameAs(previous));
        Assert.That(_view.Published!.Screens, Is.EqualTo(new[] { screen }));
        Assert.That(_view.Published.Context.ViewSize, Is.EqualTo(TerminalSize.Full));
        Assert.That(_host.Docks.OpenFlyout, Is.EqualTo(openFlyout));
        Assert.That(_view.Projected[0].Flyout?.Identity, Is.EqualTo(openFlyout));
        Assert.That(_view.PresentedSizes, Is.EqualTo(new[] { TerminalSize.Full }));
    }

    [Test]
    public void RefreshLayout_FailureKeepsStateAndDoesNotSaveThenCanRetry()
    {
        _host.Open();
        var screen = new TestScreen("first");
        _host.PushScreen(screen);
        var previous = _view.Published;
        var oldDock = _view.Projected;
        _view.OnCommit = _ => throw new InvalidOperationException("fit failed");
        var saved = 0;

        Assert.That(_host.RefreshLayout(TerminalSize.Full, UiMetricsSnapshot.Default, () => saved++), Is.False);
        Assert.That(saved, Is.Zero);
        Assert.That(_view.Published, Is.SameAs(previous));
        Assert.That(_host.TopScreen, Is.SameAs(screen));
        Assert.That(_view.Projected, Is.SameAs(oldDock));

        _view.OnCommit = null;
        Assert.That(_host.RefreshLayout(TerminalSize.Full, UiMetricsSnapshot.Default, () => saved++), Is.True);
        Assert.That(saved, Is.EqualTo(1));
        Assert.That(_host.TopScreen, Is.SameAs(screen));
    }

    [TestCase(false, false, TerminalSize.Full)]
    [TestCase(true, false, TerminalSize.Full)]
    [TestCase(false, true, TerminalSize.Medium)]
    [TestCase(true, true, TerminalSize.Medium)]
    public void SizeRail_CyclesFromThePresentedSizeAndDefersSaving(bool partition, bool backwards, TerminalSize expected)
    {
        var setting = partition ? PartitionTerminalFeature.ViewSize : TerminalStyleFeature.TerminalStyle;
        var config = new MemoryConfig();
        config.Force(setting.Name, TerminalSize.Small);
        var registry = Registry(config);
        registry.AddTerminal(Storage());
        if (partition) PartitionTerminalFeature.Register(registry, _ => new object(), _ => ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition.PartitionMode.Whitelist,
            _ => { }, _ => { }, _ => new TestScreen("settings"), new SlotActions());
        else registry.AddViewSize(setting, 10, UiActionPlacement.Rail(TerminalRailSide.Left), UiActionScope.AllViews);
        registry.Freeze();
        var docks = DockModel(registry);
        var commands = new SavingCommands();
        var context = new TerminalContext(Array.Empty<string>(), false, partition ? "partition" : "storage", commands,
            Window, viewSize: TerminalSize.Tall);
        var action = Rail(docks, context, TerminalRailSide.Left).Entries.Single(entry => entry.Id == setting.Name);

        Assert.That(action.Appearance.IconKey, Is.EqualTo("button_size_tall"));
        docks.Press(TerminalRailSide.Left, context, setting.Name, backwards);
        Assert.That(commands.Size, Is.EqualTo(expected));
        Assert.That(config.Writes, Is.Zero);
        Assert.That(config.GetSetting(setting), Is.EqualTo(TerminalSize.Small));
        commands.Save!();
        Assert.That(config.Writes, Is.EqualTo(1));
        Assert.That(config.GetSetting(setting), Is.EqualTo(expected));
    }

    [Test]
    public void ConfiguredDefault_IsUsedForMissingAndFailedViews()
    {
        var registry = new TerminalRegistry(new MemoryConfig(), _log.Add, "partition");
        registry.AddDock(TerminalRailSide.Left, "left_title");
        registry.AddTerminal(View("partition"));
        registry.AddTerminal(View("other"));
        registry.Freeze();
        var handler = new UniversalTerminalHandler(registry, _store, _log.Add);
        var docks = new UiDockModel(registry, handler, _log.Add);
        var host = new TerminalHost(registry, handler, docks, _view, Array.Empty<string>, () => false, _log.Add, Window);

        _store.Value = "missing";
        host.Open();
        Assert.That(host.CurrentTerminal, Is.EqualTo("partition"));
        _view.FailingViews.Add("other");
        host.Switch("other");
        Assert.That(host.CurrentTerminal, Is.EqualTo("partition"));
        Assert.That(_view.Calls, Has.Member("show:partition"));
        Assert.That(_store.Written, Is.Empty);
    }

    [Test]
    public void Open_ShowsTheStoredViewWithoutWriting()
    {
        _store.Value = "test";
        _host.Open();

        Assert.That(_host.CurrentTerminal, Is.EqualTo("test"));
        Assert.That(_view.Calls, Is.EqualTo(new[] { "show:test", "refresh" }));
        Assert.That(_store.Written, Is.Empty);
    }

    [Test]
    public void Switch_RestoresEachViewsSavedState()
    {
        _host.Open();
        _view.StateByView["storage"] = "search=wood";
        _host.StoreState();
        _host.Switch("test");
        Assert.That(_view.LastRestored, Is.Null);

        _view.StateByView["test"] = "scroll=3";
        _host.StoreState();
        _host.Switch("storage");

        Assert.That(_view.LastRestored, Is.EqualTo("search=wood"));
        _host.Switch("test");
        Assert.That(_view.LastRestored, Is.EqualTo("scroll=3"));
    }

    [Test]
    public void Switch_IgnoresTheShownViewUnavailableViewsAndSubScreens()
    {
        _host.Open();
        _view.Calls.Clear();

        _host.Switch("storage");
        _testAvailable = false;
        _host.Switch("test");
        _testAvailable = true;
        _host.PushScreen(new TestScreen("modules"));
        _host.Switch("test");

        Assert.That(_view.Calls, Is.EqualTo(new[] { "open:modules", "refresh" }));
    }

    [Test]
    public void SubScreen_ReturnsToTheSameViewWithoutWritingTheStore()
    {
        _store.Value = "test";
        _host.Open();

        _host.Docks.Press(TerminalRailSide.Left, _host.Context, UiDockModel.ViewChooserId, false);
        _view.Calls.Clear();

        _host.PushScreen(new TestScreen("modules"));
        Assert.That(_host.Docks.OpenFlyout, Is.Null, "Entering a sub-screen closes the panel.");
        Assert.That(_host.HandleBack(), Is.True);

        Assert.That(_view.Calls, Is.EqualTo(new[] { "open:modules", "refresh", "close:modules", "refresh" }));
        Assert.That(_host.CurrentTerminal, Is.EqualTo("test"));
        Assert.That(_store.Written, Is.Empty);
        Assert.That(_host.HandleBack(), Is.False, "Without a sub-screen the caller closes the window.");
    }

    [Test]
    public void PushScreen_StacksPagesAndBackReturnsOneAtATime()
    {
        _host.Open();
        _view.Calls.Clear();
        var list = new TestScreen("list");
        var editor = new TestScreen("editor");

        _host.PushScreen(list);
        _host.PushScreen(editor);
        Assert.That(_host.TopScreen, Is.SameAs(editor));
        Assert.That(_host.Context.ScreenId, Is.EqualTo("editor"));
        Assert.That(_host.Context.ScreenDepth, Is.EqualTo(2));

        Assert.That(_host.HandleBack(), Is.True);
        Assert.That(_host.TopScreen, Is.SameAs(list));
        Assert.That(_host.HandleBack(), Is.True);
        Assert.That(_host.InSubScreen, Is.False);
        Assert.That(_host.Context.ScreenId, Is.Null);

        Assert.That(_view.Calls, Is.EqualTo(new[]
        {
            "open:list", "refresh", "open:editor/over:list", "refresh",
            "close:editor/reveal:list", "refresh", "close:list", "refresh"
        }));
    }

    [Test]
    public void PushScreen_RefusesTheSamePageTwice()
    {
        _host.Open();
        var page = new TestScreen("page");
        _host.PushScreen(page);

        Assert.Throws<InvalidOperationException>(new Action(() => _host.PushScreen(page)));
        Assert.That(_host.Screens, Has.Count.EqualTo(1));
    }

    [Test]
    public void PopToView_ClosesEveryPageFromTheTop()
    {
        _host.Open();
        _host.PushScreen(new TestScreen("a"));
        _host.PushScreen(new TestScreen("b"));
        _view.Calls.Clear();

        _host.PopToView();

        Assert.That(_host.InSubScreen, Is.False);
        Assert.That(_view.Calls, Is.EqualTo(new[] { "close:b/reveal:a", "close:a", "refresh" }));
    }

    [Test]
    public void Selection_ComesFromTheViewOnlyOverTheView()
    {
        _host.Open();
        var entry = new DisplayEntry("g1", new[] { new TerminalEntry(new ItemKey("apple"), 1, "Apple", "a") });
        _view.Selection = new[] { entry };

        Assert.That(_host.Context.Selection, Is.EqualTo(new[] { entry }));
        _host.PushScreen(new TestScreen("page"));
        Assert.That(_host.Context.Selection, Is.Empty, "A sub-screen hides the view's selection.");
    }

    [Test]
    public void ClearSelection_ClearsTheViewAndRefreshesTheDocks()
    {
        _host.Open();
        _view.Calls.Clear();

        _host.ClearSelection();

        Assert.That(_view.Calls, Is.EqualTo(new[] { "clear-selection", "refresh" }));
    }

    [Test]
    public void Invalidate_FallsBackToStorageWithoutWriting()
    {
        _store.Value = "test";
        _host.Open();
        _view.Calls.Clear();

        _testAvailable = false;
        _host.Invalidate();

        Assert.That(_host.CurrentTerminal, Is.EqualTo("storage"));
        Assert.That(_view.Calls, Is.EqualTo(new[] { "show:storage", "refresh" }));
        Assert.That(_store.Value, Is.EqualTo("test"));
    }

    [Test]
    public void Invalidate_UnderSubScreensWaitsForTheLastReturn()
    {
        _store.Value = "test";
        _host.Open();
        _host.PushScreen(new TestScreen("modules"));
        _host.PushScreen(new TestScreen("detail"));
        _view.Calls.Clear();

        _testAvailable = false;
        _host.Invalidate();
        Assert.That(_view.Calls, Is.EqualTo(new[] { "refresh" }), "The pages stay open.");

        _host.PopScreen();
        Assert.That(_view.Calls, Does.Not.Contain("show:storage"));
        _host.PopScreen();
        Assert.That(_view.Calls, Does.Contain("show:storage"));
        Assert.That(_host.CurrentTerminal, Is.EqualTo("storage"));
    }

    [Test]
    public void FailingView_FallsBackToStorageAndForgetsItsState()
    {
        _store.Value = "test";
        _view.FailingViews.Add("test");

        _host.Open();

        Assert.That(_host.CurrentTerminal, Is.EqualTo("storage"));
        Assert.That(_view.Calls, Is.EqualTo(new[] { "show:test", "show:storage", "refresh" }));
        Assert.That(_log, Has.Some.Contains("build=failed name=test"));
        Assert.That(_store.Written, Is.Empty);
    }

    [Test]
    public void Close_ReleasesThePagesFromTheTopAndForgetsStates()
    {
        _host.Open();
        _view.StateByView["storage"] = "kept";
        _host.StoreState();
        _host.PushScreen(new TestScreen("a"));
        _host.PushScreen(new TestScreen("b"));
        _view.Calls.Clear();

        _host.Close();
        Assert.That(_view.Calls, Is.EqualTo(new[] { "close:b/reveal:a", "close:a" }));
        Assert.That(_host.InSubScreen, Is.False);

        _host.Open();
        _host.Switch("test");
        _host.Switch("storage");
        Assert.That(_view.LastRestored, Is.Null, "States last only while the window is open.");
    }

    [Test]
    public void SettingChanges_ReachTheViewAndTheDocks()
    {
        _host.Open();
        _view.Calls.Clear();

        _host.Docks.Press(TerminalRailSide.Left, _host.Context, "shade", false);

        Assert.That(_view.Calls, Is.EqualTo(new[] { "setting:shade", "refresh" }));
    }

    [Test]
    public void SubScreenThatFailsToOpen_IsNotPushed()
    {
        _host.Open();
        _host.PushScreen(new TestScreen("list"));
        _view.Calls.Clear();
        _view.FailingScreens.Add("page");

        _host.PushScreen(new TestScreen("page"));

        Assert.That(_host.TopScreen?.ScreenId, Is.EqualTo("list"));
        Assert.That(_view.Calls, Is.EqualTo(new[] { "open:page/over:list" }));
        Assert.That(_log, Has.Some.Contains("open=failed id=page"));
    }

    [Test]
    public void SubScreenThatFailsToOpen_StillAppliesAFallbackRaisedMeanwhile()
    {
        _store.Value = "test";
        _host.Open();
        _view.FailingScreens.Add("page");
        _view.OnOpen = _ =>
        {
            // The view's module went away before the page gave up.
            _testAvailable = false;
            _host.Invalidate();
        };

        _host.PushScreen(new TestScreen("page"));

        Assert.That(_host.InSubScreen, Is.False);
        Assert.That(_host.CurrentTerminal, Is.EqualTo("storage"));
        Assert.That(_view.Shown, Is.EqualTo("storage"));
        Assert.That(_store.Value, Is.EqualTo("test"), "The fallback does not rewrite the stored view.");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FailedSwitch_KeepsPlayerChoiceSelectionAndDock(bool failDuringCommit)
    {
        _host.Open();

        _host.Docks.Press(TerminalRailSide.Left, _host.Context, UiDockModel.ViewChooserId, false);
        var selected = new DisplayEntry("selected", new[] { new TerminalEntry(new ItemKey("apple"), 1, "Apple", "a") });
        _view.Selection = new[] { selected };
        var current = _view.Published;
        if (failDuringCommit) _view.OnCommit = _ => throw new InvalidOperationException("layout failed");
        else _view.FailingViews.Add("test");

        SelectOpen(_host.Docks, _host.Context, "test");

        Assert.That(_host.CurrentTerminal, Is.EqualTo("storage"));
        Assert.That(_view.Published, Is.SameAs(current));
        Assert.That(_host.Context.Selection, Is.EqualTo(new[] { selected }));
        Assert.That(_host.Docks.OpenFlyout?.TriggerId, Is.EqualTo(UiDockModel.ViewChooserId));
        Assert.That(_store.Written, Is.Empty);
    }

    [Test]
    public void PagePublication_WhileHeldUsesLatestScopeEvenForAnotherInstanceOfSameScreen()
    {
        _view.ButtonHeld = true;
        Assert.That(_host.Open(), Is.True);
        var first = new TestScreen("first");
        _host.PushScreen(first);
        var old = _view.Published!;
        Assert.That(_view.Projected[0].Entries.Select(button => button.Id), Does.Contain("first"));
        _host.PushScreen(new TestScreen("second"));
        Assert.That(_view.Projected[0].Entries.Select(button => button.Id), Is.EqualTo(new[] { "second" }));
        _host.PopScreen();
        Assert.That(_view.Projected[0].Entries.Select(button => button.Id), Is.EqualTo(new[] { "first" }));
        _host.PopScreen();
        _host.PushScreen(new TestScreen("first"));
        Assert.That(_host.IsCurrentPage(old.Identity), Is.False);
        Assert.That(_host.IsCurrentPage(_view.Published!.Identity), Is.True);
        _view.Calls.Clear();
        _host.Invalidate();
        Assert.That(_view.Calls, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Pop_WhenCandidateGoesStaleDuringCommitRetainsTheTop(bool sessionChanged)
    {
        _host.Open();
        var top = new TestScreen("first");
        _host.PushScreen(top);
        var active = _view.Published;
        _view.OnCommit = _ =>
        {
            if (sessionChanged) _view.IsSessionCurrent = false;
            else _host.Invalidate();
        };

        _host.PopScreen();

        Assert.That(_host.TopScreen, Is.SameAs(top));
        Assert.That(_view.Published, Is.SameAs(active));
    }

    [Test]
    public void Close_DuringCandidatePreparationDiscardsItWithoutPublishingOrReturning()
    {
        _host.Open();
        var previous = _view.Published;
        _view.OnOpen = _ => _host.Close();

        _host.PushScreen(new TestScreen("first"));

        Assert.That(_host.HasPublishedPage, Is.False);
        Assert.That(_host.Screens, Is.Empty);
        Assert.That(_view.Published, Is.SameAs(previous));
        Assert.That(_store.Written, Is.Empty);
    }

    [Test]
    public void Pop_WhenCategoryListFitFailsRetainsEditorAndDockUntilRetry()
    {
        _host.Open();
        var list = new TestScreen("first");
        var editor = new TestScreen("second");
        _host.PushScreen(list);
        _host.PushScreen(editor);
        var active = _view.Published;
        var dock = _view.Projected;
        _view.Calls.Clear();
        _view.OnCommit = proposed =>
        {
            if (ReferenceEquals(proposed.TopScreen, list)) throw new InvalidOperationException("List fit failed.");
        };

        _host.PopScreen();

        Assert.That(_host.Screens, Is.EqualTo(new[] { list, editor }));
        Assert.That(_view.Published, Is.SameAs(active));
        Assert.That(_view.Projected, Is.SameAs(dock));
        Assert.That(_view.Calls, Is.Empty);

        _view.OnCommit = null;
        _host.PopScreen();

        Assert.That(_host.TopScreen, Is.SameAs(list));
        Assert.That(_view.Projected[0].Entries.Select(button => button.Id), Is.EqualTo(new[] { "first" }));
        Assert.That(_view.Calls, Is.EqualTo(new[] { "close:second/reveal:first", "refresh" }));
    }

    [Test]
    public void Pop_SkipsUnavailableCoveredPageAndReturnsToView()
    {
        var registry = Registry(log: _log.Add);
        registry.AddTerminal(Storage());
        registry.Freeze();
        var handler = new UniversalTerminalHandler(registry, new MemoryStore(), _log.Add);
        var docks = new UiDockModel(registry, handler, _log.Add);
        var host = new TerminalHost(registry, handler, docks, _view, () => Array.Empty<string>(), () => false, _log.Add, Window,
            canReveal: screen => screen.ScreenId != "deleted");
        host.Open();
        host.PushScreen(new TestScreen("deleted"));
        host.PushScreen(new TestScreen("child"));

        host.PopScreen();

        Assert.That(host.Screens, Is.Empty);
        Assert.That(host.TopScreen, Is.Null);
        Assert.That(_view.Published?.TopScreen, Is.Null);
    }

    [Test]
    public void Return_WhenFallbackFailsRetainsScreenAndChoiceUntilRetry()
    {
        _store.Value = "test";
        _host.Open();
        var screen = new TestScreen("first");
        _host.PushScreen(screen);
        _testAvailable = false;
        _host.Invalidate();
        _view.FailingViews.Add("storage");

        _host.PopScreen();

        Assert.That(_host.TopScreen, Is.SameAs(screen));
        Assert.That(_host.CurrentTerminal, Is.EqualTo("test"));
        Assert.That(_store.Written, Is.Empty);
        _view.FailingViews.Clear();
        _host.PopScreen();
        Assert.That(_host.TopScreen, Is.Null);
        Assert.That(_host.CurrentTerminal, Is.EqualTo("storage"));
        Assert.That(_store.Value, Is.EqualTo("test"));
    }

    private sealed class SlotActions : ISlotDockActions
    {
        public int SelectedCount(TerminalContext context) => 0;
        public void Configure(TerminalContext context) { }
        public void Delete(TerminalContext context) { }
        public void Duplicate(TerminalContext context) { }
        public void ClearLink(TerminalContext context) { }
    }

    private sealed class SavingCommands : ITerminalCommands
    {
        public TerminalSize Size { get; private set; }
        public Action? Save { get; private set; }
        public void ChangeViewSize(TerminalSize size, Action save) => (Size, Save) = (size, save);
        public void PushScreen(ITerminalScreen screen) { }
        public void PopScreen() { }
        public void PopToView() { }
        public void ClearSelection() { }
        public void ShowMessage(string textKey) { }
        public void StoreState() { }
        public void Switch(string terminalName) { }
        public void NotifySettingChanged(string settingName) { }
    }

}
