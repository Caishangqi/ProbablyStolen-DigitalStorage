using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Fluids;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.ExtractDestination;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Ui;
using ProbablyStolen.DigitalStorage.Platform.Client;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

public sealed class UiMetricsServiceTests
{
    [TestCase(SizeTier.Large, IconMarginTier.Standard, SizeTier.Default)]
    [TestCase(SizeTier.Default, IconMarginTier.Loose, SizeTier.Default)]
    [TestCase(SizeTier.Default, IconMarginTier.Standard, SizeTier.Large)]
    public void Apply_SameTerminalSizeAndChangedMetrics_PublishesThenSavesOnce(SizeTier slot, IconMarginTier margin, SizeTier dock)
    {
        var fixture = new Fixture();
        var original = fixture.Service.Current;
        var expected = UiMetricsSnapshot.Create(slot, slot, margin, dock);
        fixture.Secondary.Accept = false;

        if (slot != original.RequestedTier) fixture.Service.SetSlotSize(fixture.Initiator, slot);
        else if (margin != original.MarginTier) fixture.Service.SetIconMargin(fixture.Initiator, margin);
        else fixture.Service.SetDockButtonSize(fixture.Initiator, dock);

        Assert.That(fixture.Calls, Is.EqualTo(new[] { "initiator:attempt", "initiator:publish", "save", "secondary:attempt" }));
        Assert.That(fixture.Initiator.PresentedSize, Is.EqualTo(TerminalSize.Medium));
        Assert.That(fixture.Initiator.Metrics, Is.EqualTo(expected));
        Assert.That(fixture.Secondary.Requested, Is.EqualTo((TerminalSize.Tall, expected)));
        Assert.That(fixture.Service.Current, Is.EqualTo(expected));

        fixture.Calls.Clear();
        fixture.Secondary.Accept = true;
        fixture.Advance();
        fixture.Advance();
        Assert.That(fixture.Calls, Is.EqualTo(new[] { "secondary:attempt", "secondary:publish" }));
    }

    [Test]
    public void Apply_InteractionBlocksLayout_CommitsOnceAfterTheGestureClears()
    {
        var fixture = new Fixture();
        fixture.Initiator.CanRefreshLayoutNow = false;
        fixture.Service.SetDockButtonSize(fixture.Initiator, SizeTier.Large);
        fixture.Advance();
        Assert.That(fixture.Calls, Is.Empty);
        Assert.That(fixture.Settings.DockButtonSize, Is.EqualTo(SizeTier.Default));

        fixture.Initiator.CanRefreshLayoutNow = true;
        fixture.Advance();
        fixture.Advance();
        Assert.That(fixture.Calls, Is.EqualTo(new[] { "initiator:attempt", "initiator:publish", "save", "secondary:attempt", "secondary:publish" }));
        Assert.That(fixture.Initiator.PresentedSize, Is.EqualTo(TerminalSize.Medium));
        Assert.That(fixture.Initiator.Metrics.DockTier, Is.EqualTo(SizeTier.Large));
        Assert.That(fixture.Settings.DockButtonSize, Is.EqualTo(SizeTier.Large));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Apply_ActualLayoutAttemptFails_DropsSaveUntilANewChoice(bool deferred)
    {
        var fixture = new Fixture();
        fixture.Initiator.CanRefreshLayoutNow = !deferred;
        fixture.Initiator.Accept = false;
        fixture.Service.SetSlotSize(fixture.Initiator, SizeTier.Large);
        Assert.That(fixture.Calls, Has.Count.EqualTo(deferred ? 0 : 1));
        fixture.Initiator.CanRefreshLayoutNow = true;
        fixture.Advance();
        Assert.That(fixture.Calls, Is.EqualTo(new[] { "initiator:attempt" }));

        fixture.Initiator.Accept = true;
        fixture.Advance();
        fixture.Advance();
        Assert.That(fixture.Calls, Is.EqualTo(new[] { "initiator:attempt" }));
        Assert.That(fixture.Settings.SlotSize, Is.EqualTo(SizeTier.Default));
        Assert.That(fixture.Service.Current, Is.EqualTo(UiMetricsSnapshot.Default));

        fixture.Service.SetSlotSize(fixture.Initiator, SizeTier.Large);
        Assert.That(fixture.Settings.SlotSize, Is.EqualTo(SizeTier.Large));
        Assert.That(fixture.Calls.FindAll(call => call == "save"), Has.Count.EqualTo(1));
    }

    [Test]
    public void Apply_PageChangesWhileWaiting_DropsTheStaleChoice()
    {
        var fixture = new Fixture();
        fixture.Initiator.CanRefreshLayoutNow = false;
        fixture.Service.SetIconMargin(fixture.Initiator, IconMarginTier.Loose);
        var oldPage = fixture.Initiator.LayoutIdentity;
        fixture.Initiator.LayoutIdentity = new UiBuildContext(oldPage.WindowId, oldPage.Session, oldPage.Generation + 1);
        fixture.Advance();
        fixture.Initiator.CanRefreshLayoutNow = true;
        fixture.Advance();

        Assert.That(fixture.Calls, Is.Empty);
        Assert.That(fixture.Settings.IconMargin, Is.EqualTo(IconMarginTier.Standard));
    }

    private sealed class Fixture
    {
        private float _now;

        internal Fixture()
        {
            Settings = new Settings(Calls);
            Initiator = new Window("initiator", Calls, Settings.Size);
            Secondary = new Window("secondary", Calls, Settings.PartitionSize) { UsesPartitionSize = true };
            Service = new UiMetricsService(Settings, _ => { }, () => (1920, 1080, 1), () => _now);
            Service.Register(Initiator);
            Service.Register(Secondary);
        }

        internal List<string> Calls { get; } = new();
        internal Settings Settings { get; }
        internal Window Initiator { get; }
        internal Window Secondary { get; }
        internal UiMetricsService Service { get; }

        internal void Advance()
        {
            _now += 1;
            Service.RetryPending();
        }
    }

    private sealed class Window : IUiLayoutWindow
    {
        private readonly string _name;
        private readonly List<string> _calls;

        internal Window(string name, List<string> calls, TerminalSize size) => (_name, _calls, PresentedSize) = (name, calls, size);
        internal bool Accept { get; set; } = true;
        internal UiMetricsSnapshot Metrics { get; private set; } = UiMetricsSnapshot.Default;
        internal (TerminalSize Size, UiMetricsSnapshot Metrics)? Requested { get; private set; }
        public bool IsLayoutSessionCurrent => true;
        public bool UsesPartitionSize { get; init; }
        public TerminalSize PresentedSize { get; private set; }
        public UiBuildContext LayoutIdentity { get; set; } = new(Guid.NewGuid(), 1, 1);
        public bool CanRefreshLayoutNow { get; set; } = true;

        public bool TryRefreshLayout(TerminalSize size, UiMetricsSnapshot metrics, Action? save)
        {
            _calls.Add(_name + ":attempt");
            Requested = (size, metrics);
            if (!Accept) return false;
            (PresentedSize, Metrics) = (size, metrics);
            _calls.Add(_name + ":publish");
            save?.Invoke();
            return true;
        }
    }

    private sealed class Settings : ITerminalViewSettings
    {
        private readonly List<string> _calls;
        private SizeTier _slotSize;
        private IconMarginTier _iconMargin = IconMarginTier.Standard;
        private SizeTier _dockButtonSize;

        internal Settings(List<string> calls) => _calls = calls;
        public TerminalSortOrder SortOrder { get; set; }
        public TerminalSortDirection SortDirection { get; set; }
        public TerminalSize Size { get; set; } = TerminalSize.Medium;
        public bool HideOperationHints => false;
        public FluidTooltipOptions FluidTooltip => FluidTooltipOptions.All;
        public TerminalSize PartitionSize { get; set; } = TerminalSize.Tall;
        public ExtractionPreference ExtractionPreference { get; set; }

        public SizeTier SlotSize
        {
            get => _slotSize;
            set { _slotSize = value; _calls.Add("save"); }
        }

        public IconMarginTier IconMargin
        {
            get => _iconMargin;
            set { _iconMargin = value; _calls.Add("save"); }
        }

        public SizeTier DockButtonSize
        {
            get => _dockButtonSize;
            set { _dockButtonSize = value; _calls.Add("save"); }
        }
    }
}
