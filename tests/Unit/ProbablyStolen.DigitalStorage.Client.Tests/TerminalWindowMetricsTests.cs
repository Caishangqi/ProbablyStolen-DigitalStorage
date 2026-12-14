using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Client.Tests;

[TestFixture]
public sealed class TerminalWindowMetricsTests
{
    private static readonly UiMetricsSnapshot Default = UiMetricsSnapshot.Default;

    private static UiMetricsSnapshot At(SizeTier tier) => UiMetricsSnapshot.Create(tier, tier, IconMarginTier.Standard, SizeTier.Default);

    [TestCase(-1000, 960, 176, -392)]
    [TestCase(1000, 960, 176, 392)]
    [TestCase(0, 960, 176, 0)]
    [TestCase(25, 960, 176, 25)]
    [TestCase(1000, 540, 188, 176)]
    [TestCase(-1000, 540, 188, -176)]
    [TestCase(1000, 100, 188, 44)]
    [TestCase(-1000, 100, 188, -44)]
    [TestCase(1000, 100, 300, 100)]
    public void WindowOffset_KeepsTheEntireWindowInsideTheViewport(float requested, float viewport, float window, float expected)
    {
        Assert.That(TerminalWindowMetrics.GetClampedOffset(requested, viewport, window), Is.EqualTo(expected));
    }

    [Test]
    public void OversizedWindow_IsCenteredForViewportEdgeCropping()
    {
        Assert.That(TerminalWindowMetrics.GetClampedOffset(400, 500, 900), Is.EqualTo(200));
        Assert.That(TerminalWindowMetrics.GetClampedOffset(-400, 500, 900), Is.EqualTo(-200));
        Assert.That(TerminalWindowMetrics.GetClampedOffset(50, 500, 900), Is.EqualTo(50));
        Assert.That(TerminalWindowMetrics.GetClampedOffset(400, 300, 900), Is.EqualTo(300));
    }

    [Test]
    public void WindowOffset_HandlesMarginsAndInvalidGeometry()
    {
        Assert.That(TerminalWindowMetrics.GetClampedOffset(1000, 960, 176, 8), Is.EqualTo(384));
        Assert.That(TerminalWindowMetrics.GetClampedOffset(float.NaN, 960, 176), Is.Zero);
        Assert.That(TerminalWindowMetrics.GetClampedOffset(100, 0, 176), Is.Zero);
    }

    [Test]
    public void DefaultGrid_KeepsThirtySixSlotsAndFitsGridAndScrollbar()
    {
        Assert.That(TerminalWindowMetrics.Columns * TerminalWindowMetrics.Rows, Is.EqualTo(36));
        Assert.That(TerminalWindowMetrics.GetGridWidth(Default) + TerminalWindowMetrics.ScrollbarGap +
            TerminalWindowMetrics.ScrollbarWidth, Is.EqualTo(TerminalWindowMetrics.GetWidth(Default, 0) - 32));
        // Search row, grid and status row with the content spacing fill the frame exactly: no extra space below the
        // status row. 74 is the title, rule and the frame padding above and below.
        Assert.That(32 + TerminalWindowMetrics.GetGridHeight(Default, TerminalWindowMetrics.Rows) + 20 + 2 * 6,
            Is.EqualTo(TerminalWindowMetrics.GetHeight(Default, TerminalWindowMetrics.Rows) - 74));
    }

    [Test]
    public void Height_FollowsOnlyTheGrid()
    {
        // The function rail sits outside the frame, so short grids are not padded for it.
        Assert.That(TerminalWindowMetrics.GetHeight(Default, TerminalWindowMetrics.MinimumRows),
            Is.EqualTo(TerminalWindowMetrics.GetChrome(Default) + TerminalWindowMetrics.GetGridHeight(Default, TerminalWindowMetrics.MinimumRows)));
    }

    [TestCase(SizeTier.Default, 32, 20, 14, 0, 138)]
    [TestCase(SizeTier.Small, 34, 21, 15, 1, 141)]
    [TestCase(SizeTier.Medium, 36, 22, 16, 2, 144)]
    [TestCase(SizeTier.Large, 40, 24, 17, 3, 150)]
    public void TextRows_GrowBySmallerStepsThanTheSlots(SizeTier tier, int search, int status, int statusFont, int step,
        int chrome)
    {
        var slots = At(tier);
        Assert.That(TerminalWindowMetrics.GetSearchHeight(slots), Is.EqualTo(search));
        Assert.That(TerminalWindowMetrics.GetStatusHeight(slots), Is.EqualTo(status));
        Assert.That(TerminalWindowMetrics.GetStatusFontSize(slots), Is.EqualTo(statusFont));
        Assert.That(TerminalWindowMetrics.TextStep(slots), Is.EqualTo(step));
        // Title 40, rule 2, padding 16 twice and two 6-unit gaps around the search and status rows.
        Assert.That(TerminalWindowMetrics.GetChrome(slots), Is.EqualTo(40 + 2 + 32 + 12 + search + status).And.EqualTo(chrome));
        Assert.That(TerminalWindowMetrics.GetHeight(slots, 3), Is.EqualTo(chrome + TerminalWindowMetrics.GetGridHeight(slots, 3)));
    }

    [Test]
    public void TextRows_FollowTheSlotSizeInUseNotTheChoiceOrTheDock()
    {
        var reduced = UiMetricsSnapshot.Create(SizeTier.Large, SizeTier.Small, IconMarginTier.Standard, SizeTier.Large);
        Assert.That(TerminalWindowMetrics.GetSearchHeight(reduced), Is.EqualTo(34));
        Assert.That(TerminalWindowMetrics.TextStep(reduced), Is.EqualTo(1));
    }

    [TestCase(SizeTier.Default, 384, 432)]
    [TestCase(SizeTier.Small, 456, 504)]
    [TestCase(SizeTier.Medium, 528, 576)]
    [TestCase(SizeTier.Large, 600, 648)]
    public void Width_IsNineWholeSlotsPlusEqualFramePadding(SizeTier tier, int grid, int window)
    {
        var slots = At(tier);
        Assert.That(TerminalWindowMetrics.GetGridWidth(slots), Is.EqualTo(grid));
        // No button column inside the frame, and 16 units of frame padding on each side.
        Assert.That(TerminalWindowMetrics.GetWidth(slots, 0), Is.EqualTo(16 + grid + 4 + 12 + 16).And.EqualTo(window));
    }

    [Test]
    public void SideColumns_AddTheirWidthBesideTheGrid()
    {
        var slots = At(SizeTier.Default);
        Assert.That(TerminalWindowMetrics.GetWidth(slots, 130), Is.EqualTo(TerminalWindowMetrics.GetWidth(slots, 0) + 130));
        Assert.That(TerminalWindowMetrics.GetWidth(slots, -5), Is.EqualTo(TerminalWindowMetrics.GetWidth(slots, 0)));
    }

    [TestCase(SizeTier.Default, 40, 52, 32)]
    [TestCase(SizeTier.Small, 48, 60, 38)]
    [TestCase(SizeTier.Medium, 56, 68, 45)]
    [TestCase(SizeTier.Large, 64, 76, 51)]
    public void DockButtons_FollowTheirOwnSize(SizeTier tier, int button, int dock, int icon)
    {
        // The default and the large slot give the same dock: the dock never reads the slot size.
        foreach (var slotTier in new[] { SizeTier.Default, SizeTier.Large })
        {
            var slots = UiMetricsSnapshot.Create(slotTier, slotTier, IconMarginTier.Standard, tier);
            Assert.That(TerminalWindowMetrics.GetDockButton(slots), Is.EqualTo(button));
            Assert.That(TerminalWindowMetrics.GetDockWidth(slots),
                Is.EqualTo(button + 2 * TerminalWindowMetrics.DockPadding).And.EqualTo(dock));
            Assert.That(TerminalWindowMetrics.GetDockIcon(slots), Is.EqualTo(icon));
        }

        Assert.That(TerminalWindowMetrics.DockSpacing, Is.EqualTo(TerminalWindowMetrics.CellSpacing));
    }

    [Test]
    public void DockButtons_DoNotChangeTheWindowOrItsSizeFit()
    {
        var plain = UiMetricsSnapshot.Create(SizeTier.Large, SizeTier.Large, IconMarginTier.Standard, SizeTier.Default);
        var largeDock = UiMetricsSnapshot.Create(SizeTier.Large, SizeTier.Large, IconMarginTier.Standard, SizeTier.Large);
        Assert.That(TerminalWindowMetrics.GetWidth(largeDock, 0), Is.EqualTo(TerminalWindowMetrics.GetWidth(plain, 0)));
        Assert.That(TerminalWindowMetrics.GetHeight(largeDock, 4), Is.EqualTo(TerminalWindowMetrics.GetHeight(plain, 4)));
        Assert.That(TerminalWindowMetrics.Resolve(SizeTier.Large, IconMarginTier.Standard, SizeTier.Large)
            .EffectiveTier, Is.EqualTo(SizeTier.Large), "The requested slot size is not reduced for viewport dimensions.");
    }

    [TestCase(TerminalSize.Small, 5)]
    [TestCase(TerminalSize.Medium, 10)]
    [TestCase(TerminalSize.Tall, 15)]
    [TestCase(TerminalSize.Full, 20)]
    public void Rows_ScaleByQuarterOfTheRowsThatFit(TerminalSize size, int expected)
    {
        // 1080 px at canvas scale 2 is 1080 design units: (1080 - 80 - 138 + 3) / 43 = 20 rows fit.
        Assert.That(TerminalWindowMetrics.GetRows(size, Default, 1080f, 2f), Is.EqualTo(expected));
    }

    [TestCase(SizeTier.Small, 16)]
    [TestCase(SizeTier.Medium, 14)]
    [TestCase(SizeTier.Large, 12)]
    public void Rows_CountWholeSlotsOfTheTier(SizeTier tier, int expected)
    {
        // (1080 - 80 - chrome + 3) / (slot + 3) whole rows, the chrome growing with the text rows; never a partial row.
        Assert.That(TerminalWindowMetrics.GetRows(TerminalSize.Full, At(tier), 1080f, 2f), Is.EqualTo(expected));
    }

    [TestCase(300f, 2f)]
    [TestCase(100f, 1f)]
    public void Rows_RespectTheMinimum(float height, float canvas)
    {
        foreach (TerminalSize size in Enum.GetValues(typeof(TerminalSize)))
        {
            Assert.That(TerminalWindowMetrics.GetRows(size, Default, height, canvas), Is.EqualTo(TerminalWindowMetrics.MinimumRows));
        }
    }

    [TestCase(0f, 2f)]
    [TestCase(1080f, 0f)]
    [TestCase(float.NaN, 2f)]
    [TestCase(1080f, float.PositiveInfinity)]
    public void Rows_InvalidViewportFallsBackToTheDefault(float height, float canvas)
    {
        Assert.That(TerminalWindowMetrics.GetRows(TerminalSize.Full, Default, height, canvas), Is.EqualTo(TerminalWindowMetrics.Rows));
    }

    [TestCase(SizeTier.Default)]
    [TestCase(SizeTier.Small)]
    [TestCase(SizeTier.Medium)]
    [TestCase(SizeTier.Large)]
    public void Resolve_PreservesRequestedSize(SizeTier tier)
    {
        Assert.That(TerminalWindowMetrics.Resolve(tier, IconMarginTier.Compact, SizeTier.Large).EffectiveTier,
            Is.EqualTo(tier));
    }

    [Test]
    public void Resolve_KeepsTheRequestAndMarginBesideTheSizeInUse()
    {
        var slots = TerminalWindowMetrics.Resolve(SizeTier.Large, IconMarginTier.Compact, SizeTier.Medium);
        Assert.That((slots.RequestedTier, slots.EffectiveTier, slots.MarginTier, slots.IsReduced, slots.DockTier),
            Is.EqualTo((SizeTier.Large, SizeTier.Large, IconMarginTier.Compact, false, SizeTier.Medium)));
    }
}
