using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal.Extensions;

[TestFixture]
public sealed class StoragePresentationPipelineTests
{
    private static readonly TerminalEntry Apple = new(new ItemKey("apple"), 2, "Apple", "a");
    private static readonly TerminalEntry Apple2 = new(new ItemKey("apple", new Dictionary<string, string> { ["k"] = "2" }), 3, "Apple", "a");
    private static readonly TerminalEntry Pear = new(new ItemKey("pear"), 1, "Pear", "p");

    [Test]
    public void NoActiveProjection_UsesIdentityProjection()
    {
        var log = new List<string>();
        var pipeline = Pipeline(log, new FakeProjection(active: false, groups: null));

        var groups = pipeline.Project(new[] { Apple, Apple2, Pear }, Context(), EntryAttributes.Empty);

        Assert.That(groups.Select(group => group.Members.Count), Is.EqualTo(new[] { 1, 1, 1 }));
        Assert.That(log, Is.Empty);
    }

    [Test]
    public void OneActiveProjection_GroupsEntries()
    {
        var pipeline = Pipeline(new List<string>(), new FakeProjection(true,
            entries => new[] { new ProjectedGroup("apples", new[] { Apple, Apple2 }), new ProjectedGroup("pear", new[] { Pear }) }));

        var groups = pipeline.Project(new[] { Apple, Apple2, Pear }, Context(), EntryAttributes.Empty);

        Assert.That(groups.Single(group => group.Id == "apples").Members, Has.Count.EqualTo(2));
    }

    [Test]
    public void SeveralActiveProjections_FallBackToIdentityAndLog()
    {
        var log = new List<string>();
        var merge = new FakeProjection(true, _ => new[] { new ProjectedGroup("all", new[] { Apple, Apple2 }) });
        var pipeline = Pipeline(log, merge, new FakeProjection(true, _ => Array.Empty<ProjectedGroup>()));

        var groups = pipeline.Project(new[] { Apple, Apple2 }, Context(), EntryAttributes.Empty);

        Assert.That(groups, Has.Count.EqualTo(2));
        Assert.That(log.Single(), Does.Contain("several_active"));
    }

    [TestCase("missing")]
    [TestCase("duplicate")]
    [TestCase("mixed_items")]
    [TestCase("throws")]
    public void InvalidOrFailingProjection_FallsBackToIdentity(string mode)
    {
        var log = new List<string>();
        var projection = new FakeProjection(true, _ => mode switch
        {
            "missing" => new[] { new ProjectedGroup("a", new[] { Apple }) },
            "duplicate" => new[] { new ProjectedGroup("a", new[] { Apple, Apple }), new ProjectedGroup("b", new[] { Pear }) },
            "mixed_items" => new[] { new ProjectedGroup("a", new[] { Apple, Pear }) },
            _ => throw new InvalidOperationException()
        });

        var groups = Pipeline(log, projection).Project(new[] { Apple, Pear }, Context(), EntryAttributes.Empty);

        Assert.That(groups.Select(group => group.Members.Single()), Is.EqualTo(new[] { Apple, Pear }));
        Assert.That(log, Has.Count.EqualTo(1));
    }

    [Test]
    public void Filters_ListAnEntryOnlyWhenEveryActiveFilterListsIt()
    {
        var pipeline = TestPipelines.Of(new FakeFilter(entry => entry != Pear), new FakeFilter(entry => entry != Apple2),
            new FakeFilter(_ => false, active: false));

        var filter = pipeline.CreateFilter(Context())!;

        Assert.That(new[] { Apple, Apple2, Pear }.Where(filter), Is.EqualTo(new[] { Apple }));
        Assert.That(TestPipelines.Of(new FakeFilter(null)).CreateFilter(Context()), Is.Null, "A stage may list everything.");
        Assert.That(pipeline.CreateFilter(null), Is.Null);
    }

    [Test]
    public void FailingFilter_ListsEverythingAndReportsOnce()
    {
        var log = new List<string>();
        var pipeline = TestPipelines.Named(new (string, IStorageStage)[]
        {
            ("broken", new FakeFilter(entry => entry == Pear ? throw new InvalidOperationException() : false)),
            ("kept", new FakeFilter(entry => entry != Apple2))
        }, log: log.Add);

        var filter = pipeline.CreateFilter(Context())!;

        Assert.That(new[] { Apple, Apple2, Pear, Apple }.Where(filter), Is.EqualTo(new[] { Pear, Apple }),
            "The broken stage lists everything after it failed; the other stage keeps filtering.");
        Assert.That(log.Single(), Does.Contain("failed=filter id=broken"));
    }

    [Test]
    public void DetachedFilter_ThrowsSoTheCallerFiltersOnTheMainThread()
    {
        var pipeline = TestPipelines.Of(new FakeFilter(_ => throw new InvalidOperationException()));

        var filter = pipeline.DetachFilter(Context())!;

        Assert.Throws<InvalidOperationException>(new Action(() => filter(Apple)));
    }

    [Test]
    public void Decorations_StackByOrderKeepEachStagesOrderAndSkipFailures()
    {
        var log = new List<string>();
        var pipeline = TestPipelines.Named(new (string, IStorageStage)[]
        {
            ("late", new FakeDecorator(10, new SlotDecoration("top", 0xFFFFFF))),
            ("early", new FakeDecorator(1, new SlotDecoration("bottom", 0x00FF00), new SlotDecoration("middle", 0x0000FF))),
            ("broken", new FakeDecorator(5, null))
        }, log: log.Add);

        var decorations = pipeline.Decorate(DisplayEntry.Single(Apple), Context());

        Assert.That(decorations.Select(decoration => decoration.OverlayKey), Is.EqualTo(new[] { "bottom", "middle", "top" }));
        Assert.That(decorations[0].TintRgb, Is.EqualTo(0x00FF00));
        Assert.That(log.Count(line => line.Contains("failed=decorator")), Is.EqualTo(1));
    }

    [Test]
    public void Decoration_RefusesMissingKeysAndInvalidTints()
    {
        Assert.Throws<ArgumentException>((Action)(() => _ = new SlotDecoration("", 0)));
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => _ = new SlotDecoration("x", -1)));
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => _ = new SlotDecoration("x", 0x1000000)));
    }

    [Test]
    public void Tooltip_GroupsLinesByPanelOrderAndSkipsFailuresAndUnknownPanels()
    {
        var log = new List<string>();
        var details = new TooltipPanelDefinition("details", 0);
        var info = new TooltipPanelDefinition("info", 10);
        var pipeline = TestPipelines.Named(new (string, IStorageStage)[]
        {
            ("b", new FakeContributor(2, "info", "second")), ("a", new FakeContributor(1, details.Id, "first")),
            ("c", new FakeContributor(3, "info", "third")), ("x", new FakeContributor(0, "info", null)),
            ("lost", new FakeContributor(4, "nobody", "lost"))
        }, new[] { info, details }, log.Add);

        var panels = pipeline.Tooltip(DisplayEntry.Single(Apple), Context()).Panels;

        Assert.That(panels.Select(panel => panel.Definition), Is.EqualTo(new[] { details, info }));
        Assert.That(panels[1].Lines.Select(line => line.TextKey), Is.EqualTo(new[] { "second", "third" }));
        Assert.That(panels[1].Definition, Is.SameAs(info));
        Assert.That(log.Count(line => line.Contains("failed=tooltip")), Is.EqualTo(1));
        Assert.That(log.Count(line => line.Contains("unknown_panel")), Is.EqualTo(1));
    }

    [Test]
    public void Tooltip_PanelWithoutLinesIsNotShown()
    {
        var pipeline = TestPipelines.Named(new (string, IStorageStage)[] { ("a", new FakeContributor(0, "info", "line")) },
            new[] { new TooltipPanelDefinition("info", 10), new TooltipPanelDefinition("quiet", 20) });

        Assert.That(pipeline.Tooltip(DisplayEntry.Single(Apple), Context()).Panels.Select(panel => panel.Definition.Id),
            Is.EqualTo(new[] { "info" }));
    }

    [Test]
    public void Tooltip_BadgesAreRegisteredOnceAndOrderedWithoutPanels()
    {
        var log = new List<string>();
        var fluid = new TooltipBadgeDefinition("fluid", 5, "fluid_badge", 0x2B6F8F, 0x9FDBFF);
        var rare = new TooltipBadgeDefinition("rare", 1, "rare_badge", 0x553A85, 0xC3A6FF);
        var pipeline = TestPipelines.Named(new (string, IStorageStage)[]
        {
            ("a", new BadgeContributor(0, "fluid", "lost", "fluid")), ("b", new BadgeContributor(1, "rare")),
        }, log: log.Add, badges: new[] { fluid, rare });

        var tooltip = pipeline.Tooltip(DisplayEntry.Single(Apple), Context());

        Assert.That(tooltip.Badges, Is.EqualTo(new[] { rare, fluid }));
        Assert.That(tooltip.Panels, Is.Empty);
        Assert.That(tooltip.IsEmpty, Is.False);
        Assert.That(log, Is.EqualTo(new[] { "storage_pipeline skipped=tooltip id=a badge=lost reason=unknown_badge" }));
    }

    [Test]
    public void Tooltip_WithoutLinesOrBadgesIsEmpty()
    {
        var pipeline = TestPipelines.Named(Array.Empty<(string, IStorageStage)>());

        Assert.That(pipeline.Tooltip(DisplayEntry.Single(Apple), Context()), Is.SameAs(TerminalTooltip.Empty));
    }

    [Test]
    public void BadgeDefinition_RejectsMissingTextAndBadColors()
    {
        Assert.Throws<ArgumentException>((Action)(() => _ = new TooltipBadgeDefinition("", 0, "k", 0, 0)));
        Assert.Throws<ArgumentException>((Action)(() => _ = new TooltipBadgeDefinition("b", 0, "", 0, 0)));
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => _ = new TooltipBadgeDefinition("b", 0, "k", -1, 0)));
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => _ = new TooltipBadgeDefinition("b", 0, "k", 0, 0x1000000)));
        Assert.That(new TooltipBadgeDefinition("b", 0, "k", 0, 0).TextRgb, Is.EqualTo(0xFFFFFF));
    }

    [Test]
    public void PanelDefinition_KeepsAnOptionalBorder()
    {
        Assert.That(new TooltipPanelDefinition("p", 0).BorderRgb, Is.Null);
        Assert.That(new TooltipPanelDefinition("q", 0, 0xC3A6FF).BorderRgb, Is.EqualTo(0xC3A6FF));
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => _ = new TooltipPanelDefinition("p", 0, -1)));
    }

    [Test]
    public void NoContext_MeansNoStages()
    {
        var pipeline = Pipeline(new List<string>(), new FakeProjection(true, _ => throw new InvalidOperationException()));
        Assert.That(pipeline.ActiveProjection(null), Is.Null);
        Assert.That(pipeline.Project(new[] { Apple }, null, EntryAttributes.Empty), Has.Count.EqualTo(1));
        Assert.That(pipeline.Active<IStorageStage>(null), Is.Empty);
    }

    [Test]
    public void Invalidate_ChangesOnlyItsRevision()
    {
        var pipeline = StoragePresentationPipeline.Empty;
        var revision = pipeline.Revision;
        var filterRevision = pipeline.FilterRevision;

        pipeline.Invalidate();
        Assert.That(pipeline.Revision, Is.Not.EqualTo(revision));
        Assert.That(pipeline.FilterRevision, Is.EqualTo(filterRevision));
        pipeline.InvalidateFilter();
        Assert.That(pipeline.FilterRevision, Is.Not.EqualTo(filterRevision));
    }

    [Test]
    public void Attach_FollowsTheShownViewAndItsBaseViews()
    {
        var registry = TerminalFixtures.Registry();
        registry.AddTerminal(TerminalFixtures.Storage());
        registry.AddTerminal(TerminalFixtures.Derived("category", TerminalRegistry.StorageTerminalName));
        registry.AddTerminal(TerminalFixtures.View("diagnostics"));
        var storage = new CountingProvider("storage_stage", UiActionScope.View(TerminalRegistry.StorageTerminalName));
        var category = new CountingProvider("category_stage", UiActionScope.View("category"));
        registry.AddStorageStage(storage);
        registry.AddStorageStage(category);
        registry.Freeze();
        var pipeline = registry.CreateStoragePipeline(_ => { });

        Assert.That(pipeline.Attach(TerminalRegistry.StorageTerminalName), Is.True);
        Assert.That(Attached(pipeline), Is.EqualTo(new[] { "storage_stage" }));
        var revision = pipeline.Revision;
        Assert.That(pipeline.Attach("category"), Is.True);
        Assert.That(Attached(pipeline), Is.EqualTo(new[] { "category_stage", "storage_stage" }));
        Assert.That(storage.Attached, Is.EqualTo(1), "A stage stays attached while its view's lineage is shown.");
        Assert.That(pipeline.Revision, Is.Not.EqualTo(revision));
        Assert.That(pipeline.Attach("category"), Is.False);

        Assert.That(pipeline.Attach("diagnostics"), Is.True);
        Assert.That(Attached(pipeline), Is.Empty);
        Assert.That(storage.Disposed + category.Disposed, Is.EqualTo(2));
        pipeline.Attach("category");
        Assert.That(category.Attached, Is.EqualTo(2), "Showing the view again attaches a new stage.");
        pipeline.DetachAll();
        Assert.That(Attached(pipeline), Is.Empty);
        Assert.That(category.Disposed, Is.EqualTo(2));
    }

    [Test]
    public void FailingAttachOrDispose_SkipsThatStageOnly()
    {
        var log = new List<string>();
        var broken = new CountingProvider("broken", UiActionScope.AllViews) { FailAttach = true };
        var noisy = new CountingProvider("noisy", UiActionScope.AllViews) { FailDispose = true };
        var pipeline = new StoragePresentationPipeline(new IStorageStageProvider[] { broken, noisy },
            Array.Empty<TooltipPanelDefinition>(), Array.Empty<TooltipBadgeDefinition>(), TestPipelines.SameView, log.Add);

        pipeline.Attach(TerminalRegistry.StorageTerminalName);
        Assert.That(Attached(pipeline), Is.EqualTo(new[] { "noisy" }));
        pipeline.DetachAll();

        Assert.That(Attached(pipeline), Is.Empty);
        Assert.That(log, Is.EqualTo(new[] { "storage_pipeline failed=attach id=broken error=InvalidOperationException",
            "storage_pipeline failed=detach id=noisy error=InvalidOperationException" }));
    }

    [Test]
    public void StoredState_ReachesTheStageAttachedAfterARebuild()
    {
        var provider = new CountingProvider("kept", UiActionScope.AllViews);
        var pipeline = new StoragePresentationPipeline(new IStorageStageProvider[] { provider },
            Array.Empty<TooltipPanelDefinition>(), Array.Empty<TooltipBadgeDefinition>(), TestPipelines.SameView, _ => { });
        pipeline.Attach(TerminalRegistry.StorageTerminalName);
        provider.Last!.State = "chosen";

        var states = pipeline.StoreState();
        pipeline.DetachAll();
        pipeline.RestoreState(states);
        pipeline.Attach(TerminalRegistry.StorageTerminalName);

        Assert.That(provider.Last!.State, Is.EqualTo("chosen"));
        pipeline.DetachAll();
        pipeline.Attach(TerminalRegistry.StorageTerminalName);
        Assert.That(provider.Last!.State, Is.Null, "A state is given to one attachment only.");
    }

    [Test]
    public void Active_ListsAttachedActiveStagesWithTheCapabilityByStageId()
    {
        var on = new FakeFilter(null);
        var off = new FakeFilter(null, active: false);
        var pipeline = TestPipelines.Named(new (string, IStorageStage)[]
        {
            ("b", on), ("c", off), ("a", new FakeDecorator(0))
        });

        Assert.That(pipeline.Active<IEntryFilterStage>(Context()), Is.EqualTo(new[] { on }));
        Assert.That(pipeline.Active<IStorageStage>(Context()).Count, Is.EqualTo(2));
        Assert.That(pipeline.StageId(on), Is.EqualTo("b"));
        Assert.That(pipeline.StageId(new FakeFilter(null)), Is.Null);
    }

    [Test]
    public void Registry_RefusesDuplicateStageIdsScreenScopesAndRegistrationAfterFreeze()
    {
        var log = new List<string>();
        var registry = new TerminalRegistry(new MemoryConfig(), log.Add);
        registry.AddTerminal(new TerminalDefinition(TerminalRegistry.StorageTerminalName, 0, "s", _ => true, window => window));

        Assert.That(registry.AddStorageStage(StorageStages.Shared("x", UiActionScope.AllViews,
            new FakeProjection(true, null))), Is.True);
        Assert.That(registry.AddStorageStage(StorageStages.Shared("x", UiActionScope.AllViews,
            new FakeDecorator(0))), Is.False);
        Assert.That(log.Single(), Does.Contain("id=x"));
        Assert.Throws<ArgumentException>(new Action(() => registry.AddStorageStage(
            StorageStages.Shared("screen", UiActionScope.Screen("page"), new FakeDecorator(0)))));
        Assert.That(registry.AddTooltipPanel(new TooltipPanelDefinition("info", 10)), Is.True);
        Assert.That(registry.AddTooltipPanel(new TooltipPanelDefinition("info", 5)), Is.False);
        Assert.That(registry.TooltipPanels.Select(panel => panel.Id), Is.EqualTo(new[] { "info" }));
        Assert.That(registry.AddTooltipBadge(new TooltipBadgeDefinition("fluid", 0, "fluid_badge", 0, 0)), Is.True);
        Assert.That(registry.AddTooltipBadge(new TooltipBadgeDefinition("fluid", 1, "other", 0, 0)), Is.False);
        Assert.That(log.Last(), Is.EqualTo("terminal_registry refused=tooltip_badge id=fluid reason=duplicate"));
        Assert.That(registry.TooltipBadges.Select(badge => badge.TextKey), Is.EqualTo(new[] { "fluid_badge" }));
        Assert.That(registry.StorageStages.Select(stage => stage.Id), Is.EqualTo(new[] { "x" }));
        registry.Freeze();
        Assert.Throws<InvalidOperationException>(new Action(() => registry.AddStorageStage(
            StorageStages.Shared("z", UiActionScope.AllViews, new FakeDecorator(0)))));
        Assert.Throws<InvalidOperationException>(new Action(() => registry.AddTooltipPanel(new TooltipPanelDefinition("late", 0))));
        Assert.Throws<InvalidOperationException>(new Action(() => registry.AddTooltipBadge(new TooltipBadgeDefinition("late", 0, "k", 0, 0))));
        var pipeline = registry.CreateStoragePipeline(_ => { });
        Assert.That(pipeline.ActiveProjection(Context()), Is.Null, "Nothing runs before a view attaches the stages.");
        pipeline.Attach(TerminalRegistry.StorageTerminalName);
        Assert.That(pipeline.ActiveProjection(Context()), Is.Not.Null);
    }

    private static IEnumerable<string> Attached(StoragePresentationPipeline pipeline) =>
        pipeline.Active<IStorageStage>(Context()).Select(stage => pipeline.StageId(stage)!);

    private static StoragePresentationPipeline Pipeline(List<string> log, params IStorageStage[] stages) =>
        TestPipelines.Named(stages.Select((stage, index) => ("p" + index, stage)), log: log.Add);

    private static TerminalContext Context() => TerminalFixtures.Context();

    private abstract class FakeStage : IStorageStage
    {
        private readonly bool _active;

        protected FakeStage(bool active) => _active = active;

        public bool IsActive(TerminalContext context) => _active;

        public void Dispose()
        {
        }
    }

    private sealed class FakeProjection : FakeStage, IProjectionStage
    {
        private readonly Func<IReadOnlyList<TerminalEntry>, IReadOnlyList<ProjectedGroup>>? _groups;

        internal FakeProjection(bool active, Func<IReadOnlyList<TerminalEntry>, IReadOnlyList<ProjectedGroup>>? groups)
            : base(active) => _groups = groups;

        public IReadOnlyCollection<string> RequiredAttributes => Array.Empty<string>();

        public IReadOnlyList<ProjectedGroup> Project(IReadOnlyList<TerminalEntry> entries, TerminalContext context,
            EntryAttributes attributes) => _groups!(entries);
    }

    private sealed class FakeFilter : FakeStage, IEntryFilterStage
    {
        private readonly Func<TerminalEntry, bool>? _lists;

        internal FakeFilter(Func<TerminalEntry, bool>? lists, bool active = true) : base(active) => _lists = lists;

        public Func<TerminalEntry, bool>? CreateFilter(TerminalContext context) => _lists;
    }

    private sealed class FakeDecorator : FakeStage, ISlotDecorationStage
    {
        private readonly SlotDecoration[]? _decorations;

        internal FakeDecorator(int order, params SlotDecoration[]? decorations) : base(true)
        {
            Order = order;
            _decorations = decorations;
        }

        public int Order { get; }

        public void Decorate(DisplayEntry entry, TerminalContext context, SlotDecorationSink sink)
        {
            if (_decorations == null) throw new InvalidOperationException();
            foreach (var decoration in _decorations) sink.Add(decoration.OverlayKey, decoration.TintRgb);
        }
    }

    private sealed class BadgeContributor : FakeStage, ITooltipStage
    {
        private readonly string[] _badges;

        internal BadgeContributor(int order, params string[] badges) : base(true)
        {
            Order = order;
            _badges = badges;
        }

        public int Order { get; }

        public void Contribute(DisplayEntry entry, TerminalContext context, EntryAttributes attributes, EntryTooltipSink sink)
        {
            foreach (var badge in _badges) sink.Badge(badge);
        }
    }

    private sealed class FakeContributor : FakeStage, ITooltipStage
    {
        private readonly string _panel;
        private readonly string? _line;

        internal FakeContributor(int order, string panel, string? line) : base(true)
        {
            Order = order;
            _panel = panel;
            _line = line;
        }

        public int Order { get; }

        public void Contribute(DisplayEntry entry, TerminalContext context, EntryAttributes attributes, EntryTooltipSink sink)
        {
            if (_line == null) throw new InvalidOperationException();
            sink.Body(_panel, _line);
        }
    }

    private sealed class CountingProvider : IStorageStageProvider
    {
        internal CountingProvider(string id, UiActionScope scope)
        {
            Id = id;
            Scope = scope;
        }

        public string Id { get; }

        public UiActionScope Scope { get; }

        internal bool FailAttach { get; set; }

        internal bool FailDispose { get; set; }

        internal int Attached { get; private set; }

        internal int Disposed { get; private set; }

        internal StoredStage? Last { get; private set; }

        public IStorageStage Attach(StorageStageHost host)
        {
            if (FailAttach) throw new InvalidOperationException();
            Attached++;
            return Last = new StoredStage(this);
        }

        internal sealed class StoredStage : IStoredStage
        {
            private readonly CountingProvider _owner;

            internal StoredStage(CountingProvider owner) => _owner = owner;

            internal string? State { get; set; }

            public bool IsActive(TerminalContext context) => true;

            public object? StoreState() => State;

            public void RestoreState(object? state) => State = (string?)state;

            public void Dispose()
            {
                _owner.Disposed++;
                if (_owner.FailDispose) throw new InvalidOperationException();
            }
        }
    }
}
