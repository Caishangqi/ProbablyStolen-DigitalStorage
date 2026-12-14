using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

[TestFixture]
public sealed class ActionGroupLayoutTests
{
    [Test]
    public void PlaceGroup_ReservesTheOpposingRailAndItsSingleGap()
    {
        var bounds = SelectionPanelLayout.ExcludeOpposingDock(0, 600, TerminalRailSide.Left,
            opposingDockLeft: 195, opposingDockRight: 247, panelGap: 4);
        Assert.That(bounds, Is.EqualTo((0f, 191f)));

        var result = SelectionPanelLayout.PlaceGroup(2, TerminalRailSide.Left, UiActionGroupLayout.InwardHorizontalFirst,
            40, 3, 6, dockLeft: 80, dockRight: 132, triggerY: 124,
            viewportLeft: bounds.Left, viewportRight: bounds.Right, viewportTop: 0, viewportBottom: 600, panelGap: 4)!.Value;

        Assert.That(result.Placement.X, Is.EqualTo(136f));
        Assert.That(result.Placement.X + result.Geometry.Width, Is.LessThanOrEqualTo(bounds.Right));
    }

    [Test]
    public void PlaceGroup_LeftDefaultFitsOutwardExactlyAndCentresShortFinalColumn()
    {
        var result = SelectionPanelLayout.PlaceGroup(5, TerminalRailSide.Left, UiActionGroupLayout.Default,
            40, 3, 6, dockLeft: 180, dockRight: 232, triggerY: 124,
            viewportLeft: 81, viewportRight: 360, viewportTop: 0, viewportBottom: 256, panelGap: 4)!.Value;
        var (geometry, placement) = result;

        Assert.That((placement.X, placement.Y, placement.Flipped), Is.EqualTo((81f, 118f, false)));
        Assert.That((geometry.Columns, geometry.Rows, geometry.Count, geometry.Width, geometry.Height), Is.EqualTo((2, 3, 5, 95, 138)));
        Assert.That(placement.Y + geometry.ButtonY(0), Is.EqualTo(124f));
        Assert.That((geometry.ButtonX(0), geometry.ButtonY(0)), Is.EqualTo((6, 6)));
        Assert.That((geometry.ButtonX(1), geometry.ButtonY(1)), Is.EqualTo((6, 49)));
        Assert.That((geometry.ButtonX(2), geometry.ButtonY(2)), Is.EqualTo((6, 92)));
        Assert.That((geometry.ButtonX(3), geometry.ButtonY(3)), Is.EqualTo((49, 27)));
        Assert.That((geometry.ButtonX(4), geometry.ButtonY(4)), Is.EqualTo((49, 70)));
    }

    [TestCase(UiActionGroupLayout.Default, 82, 256, true)]
    [TestCase(UiActionGroupLayout.Default, 81, 255, true)]
    [TestCase(UiActionGroupLayout.InwardHorizontalFirst, 81, 256, false)]
    public void PlaceGroup_LeftFallbackOrOverrideFillsRowsFromTheDockPanelEdge(UiActionGroupLayout preference,
        int viewportLeft, int viewportBottom, bool flipped)
    {
        var result = SelectionPanelLayout.PlaceGroup(5, TerminalRailSide.Left, preference,
            40, 3, 6, dockLeft: 180, dockRight: 232, triggerY: 124,
            viewportLeft, viewportRight: 360, viewportTop: 0, viewportBottom, panelGap: 4)!.Value;
        var (geometry, placement) = result;

        Assert.That((placement.X, placement.Y, placement.Flipped), Is.EqualTo((236f, 118f, flipped)));
        Assert.That(placement.Y + geometry.ButtonY(0), Is.EqualTo(124f));
        Assert.That(geometry.Columns, Is.EqualTo(2));
        Assert.That((geometry.ButtonX(0), geometry.ButtonY(0)), Is.EqualTo((6, 6)));
        Assert.That((geometry.ButtonX(1), geometry.ButtonY(1)), Is.EqualTo((49, 6)));
        Assert.That((geometry.ButtonX(2), geometry.ButtonY(2)), Is.EqualTo((6, 49)));
        Assert.That(placement.Y + geometry.Height, Is.LessThanOrEqualTo(viewportBottom));
    }

    [TestCase(288, 236f, 1, false)]
    [TestCase(287, 38f, 3, true)]
    public void PlaceGroup_FallsBackOnlyWhenInwardCannotFitOneButton(int viewportRight, float x, int columns, bool flipped)
    {
        var result = SelectionPanelLayout.PlaceGroup(3, TerminalRailSide.Left, UiActionGroupLayout.InwardHorizontalFirst,
            40, 3, 6, dockLeft: 180, dockRight: 232, triggerY: 124,
            viewportLeft: 0, viewportRight, viewportTop: 0, viewportBottom: 600, panelGap: 4)!.Value;

        Assert.That((result.Placement.X, result.Geometry.Columns, result.Placement.Flipped), Is.EqualTo((x, columns, flipped)));
    }

    [Test]
    public void PlaceGroup_LeftDefaultUsesBoundedOutwardRowsWhenNeitherPreferredLayoutFits()
    {
        var result = SelectionPanelLayout.PlaceGroup(5, TerminalRailSide.Left, UiActionGroupLayout.Default,
            40, 3, 6, dockLeft: 80, dockRight: 132, triggerY: 124,
            viewportLeft: 0, viewportRight: 187, viewportTop: 0, viewportBottom: 235, panelGap: 4)!.Value;
        var (geometry, placement) = result;

        Assert.That((placement.X, placement.Y, placement.Flipped), Is.EqualTo((24f, 118f, false)));
        Assert.That((geometry.Columns, geometry.Rows, geometry.Count, geometry.Height), Is.EqualTo((1, 2, 2, 116)));
        Assert.That(placement.Y + geometry.Height, Is.EqualTo(234f));
    }

    [Test]
    public void PlaceGroup_RightDefaultOpensInwardAndAlignsFirstRow()
    {
        var result = SelectionPanelLayout.PlaceGroup(3, TerminalRailSide.Right, UiActionGroupLayout.Default,
            40, 3, 6, dockLeft: 180, dockRight: 232, triggerY: 124,
            viewportLeft: 0, viewportRight: 600, viewportTop: 0, viewportBottom: 600, panelGap: 4)!.Value;

        Assert.That(result.Placement.X + result.Geometry.Width, Is.EqualTo(176f));
        Assert.That(result.Placement.Y + result.Geometry.ButtonY(0), Is.EqualTo(124f));
        Assert.That((result.Geometry.Columns, result.Geometry.Rows, result.Placement.Flipped), Is.EqualTo((3, 1, false)));
    }

    [TestCase(0, 118f)]
    [TestCase(120, 120f)]
    public void PlaceGroup_RightExplicitOutwardOpensVerticalAtTheRightPanelEdge(int viewportTop, float y)
    {
        var result = SelectionPanelLayout.PlaceGroup(5, TerminalRailSide.Right, UiActionGroupLayout.OutwardVerticalFirst,
            40, 3, 6, dockLeft: 180, dockRight: 232, triggerY: 124,
            viewportLeft: 0, viewportRight: 331, viewportTop, viewportBottom: 600, panelGap: 4)!.Value;
        var (geometry, placement) = result;

        Assert.That((placement.X, placement.Y, placement.Flipped), Is.EqualTo((236f, y, false)));
        Assert.That((geometry.Columns, geometry.Rows, geometry.Count, geometry.Width), Is.EqualTo((2, 3, 5, 95)));
        Assert.That((geometry.ButtonX(1), geometry.ButtonY(1)), Is.EqualTo((6, 49)));
    }

    [Test]
    public void PlaceGroup_PaginatesWithinTheBottomEdgeAndAlignsFirstRow()
    {
        var result = SelectionPanelLayout.PlaceGroup(7, TerminalRailSide.Left, UiActionGroupLayout.Default,
            40, 3, 6, dockLeft: 180, dockRight: 232, triggerY: 124,
            viewportLeft: 0, viewportRight: 360, viewportTop: 0, viewportBottom: 234, panelGap: 4)!.Value;
        var (geometry, placement) = result;

        Assert.That((placement.X, placement.Y + geometry.ButtonY(0)), Is.EqualTo((236f, 124f)));
        Assert.That((geometry.Columns, geometry.Rows, geometry.Count, geometry.Height), Is.EqualTo((2, 2, 4, 116)));
        Assert.That(geometry.ButtonY(geometry.Count - 1) + 40, Is.LessThan(geometry.Height - 6 - SelectionPanelLayout.GroupPageControlHeight));
    }

    [Test]
    public void PlaceGroup_ShiftsUpOnlyEnoughToFitOneRowAndItsControls()
    {
        var result = SelectionPanelLayout.PlaceGroup(3, TerminalRailSide.Left, UiActionGroupLayout.Default,
            40, 3, 6, dockLeft: 180, dockRight: 232, triggerY: 195,
            viewportLeft: 0, viewportRight: 288, viewportTop: 0, viewportBottom: 210, panelGap: 4)!.Value;
        var (geometry, placement) = result;

        Assert.That((placement.X, placement.Y), Is.EqualTo((236f, 137f)));
        Assert.That((geometry.Count, geometry.Height), Is.EqualTo((1, 73)));
    }

    [Test]
    public void PlaceGroup_RepositionsOneRowWithoutAddingPageControls()
    {
        var result = SelectionPanelLayout.PlaceGroup(3, TerminalRailSide.Left, UiActionGroupLayout.Default,
            40, 3, 6, dockLeft: 180, dockRight: 232, triggerY: 195,
            viewportLeft: 0, viewportRight: 600, viewportTop: 0, viewportBottom: 210, panelGap: 4)!.Value;

        Assert.That((result.Placement.Y, result.Geometry.Count, result.Geometry.Height), Is.EqualTo((158f, 3, 52)));
    }

    [Test]
    public void PlaceGroup_DeclinesWhenNeitherSideFitsOneButton()
    {
        var result = SelectionPanelLayout.PlaceGroup(3, TerminalRailSide.Left, UiActionGroupLayout.Default,
            40, 3, 6, dockLeft: 44, dockRight: 96, triggerY: 124,
            viewportLeft: 0, viewportRight: 145, viewportTop: 0, viewportBottom: 600, panelGap: 4);

        Assert.That(result, Is.Null);
    }

    [Test]
    public void PlaceGroup_DeclinesWhenPaginationFooterCannotFit()
    {
        var result = SelectionPanelLayout.PlaceGroup(3, TerminalRailSide.Left, UiActionGroupLayout.Default,
            40, 3, 6, dockLeft: 44, dockRight: 96, triggerY: 12,
            viewportLeft: 0, viewportRight: 152, viewportTop: 0, viewportBottom: 72, panelGap: 4);

        Assert.That(result, Is.Null);
    }

    [TestCase(-80, -28)]
    [TestCase(160, 212)]
    public void PlaceGroup_DeclinesWhenTheDockEdgeAnchorsThePanelOutsideTheViewport(int dockLeft, int dockRight)
    {
        var result = SelectionPanelLayout.PlaceGroup(3, TerminalRailSide.Left, UiActionGroupLayout.Default,
            40, 3, 6, dockLeft, dockRight, triggerY: 124,
            viewportLeft: 0, viewportRight: 145, viewportTop: 0, viewportBottom: 600, panelGap: 4);

        Assert.That(result, Is.Null);
    }
}
