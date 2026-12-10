using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

namespace ProbablyStolen.DigitalStorage.ArchitectureTests;

[TestFixture]
public sealed class TerminalReturnPresentationTests
{
    [Test]
    public void StoragePages_PublishTheShellAndDocksBeforeBuildingTheGrid()
    {
        const string directory = "Terminal/Features/StorageTerminal/";
        var navigation = ReadSource("Terminal/TerminalWindowHost.Pages.cs");
        var storage = ReadSource(directory + "StorageTerminalView.cs");
        var body = ReadSource(directory + "StorageTerminalView.Body.cs");
        var inventory = ReadSource(directory + "StorageTerminalView.FirstLoad.cs");
        var grid = ReadSource("UiItemGrid.cs");
        var overlay = ReadSource("Terminal/TerminalLoadOverlay.cs");

        using var assertions = Assert.EnterMultipleScope();
        Assert.That(navigation, Does.Match(@"(?s)candidate\.Build\(container\);.*?candidate\.Resume\(\);.*?transaction\.Apply\(docks\.Publish, docks\.Hide\).*?view\?\.Publish\(\)"));
        Assert.That(storage, Does.Match(@"(?s)public void Publish\(\).*?_bodyShownFrame = Time\.frameCount;.*?EnsureRegistered\(\);"));
        Assert.That(body, Does.Match(@"(?s)frame == Time\.frameCount\) return;.*?load\.Advance\(\(\) => ReferenceEquals\(_bodyLoad, load\) && CanBuildBody\(\)\);"));
        Assert.That(body, Does.Match(@"(?s)load\.State == TerminalLoadState\.Pending.*?_loadOverlay\?\.Present\(load\.Progress\)"));
        Assert.That(body, Does.Match(@"(?s)MeasureBody\(shell, container\);\s*if \(!CanBuildBody\(\)\) return false;\s*NativeWindowLayer\.RebindTerminalDrag\(Window\);\s*StartInventory\(\);.*?bodyStaging\.Remove\(\);"));
        Assert.That(body, Does.Match(@"(?s)gridRoot\.SetActive\(false\);.*?foreach \(var built in _grid\.BuildSlots\(.*?yield return new TerminalLoadProgress\(TerminalLoadStage\.Slots, built, count, yieldFrame: built == count\);\s*gridRoot\.SetActive\(true\);"));
        Assert.That(ReadSource("NativeWindowLayer.cs"), Does.Contain("GetComponentsInChildren<Graphic>(false)"));
        Assert.That(grid, Does.Match(@"(?s)IEnumerable<int> BuildSlots\(.*?for \(var index = 0; index < count; index\+\+\).*?builder\.End\(\);\s*yield return index \+ 1;"));
        Assert.That(overlay, Does.Contain("TerminalLoadStage.Slots => \"terminal_load_slots\""));
        Assert.That(storage, Does.Match(@"(?s)public void Suspend\(\).*?if \(CancelBodyBuild\(\)\) ReleaseBodyControls\(\);"));
        Assert.That(storage, Does.Match(@"(?s)public void Dispose\(\).*?CancelBodyBuild\(\);\s*ReleaseBodyControls\(\);"));
        Assert.That(inventory, Does.Contain("_loadShownFrame == Time.frameCount"));
    }

    [Test]
    public void LoadingShell_UsesTheStorageReleaseGuardBeforeBuildingSlots()
    {
        const string directory = "Terminal/Features/StorageTerminal/";
        var body = ReadSource(directory + "StorageTerminalView.Body.cs");
        var storage = ReadSource(directory + "StorageTerminalView.cs");
        var load = ReadSource(directory + "StorageTerminalView.FirstLoad.cs");
        var input = ReadSource("TerminalDropInputHandler.cs");

        using var assertions = Assert.EnterMultipleScope();
        Assert.That(body, Does.Match(@"(?s)_loadOverlay\.Show\(new TerminalLoadProgress\(TerminalLoadStage.Slots, 0, Columns \* _host.Rows\)\);\s*InstallDropInput\(\);"));
        Assert.That(body, Does.Match(@"(?s)ReleaseBodyControls\(\);\s*if \(load\.State == TerminalLoadState.Cancelled\) return;\s*_bodyFailed = true;\s*_loadOverlay\?\.Failed\(""terminal_load_slots_failed""\);"));
        Assert.That(storage, Does.Match(@"(?s)InstallDropInput\(\)\s*\{\s*_dropInput = Window.root.AddComponent<TerminalDropInputHandler>\(\);.*?IsLoadingContent, BlocksIdleContentInput\);"));
        Assert.That(load, Does.Contain("_bodyShownFrame.HasValue"));
        Assert.That(input, Does.Contain("if (_isLoadingContent?.Invoke() == true) CancelLoadingRelease(keysReleased);"));
        Assert.That(input, Does.Contain("if (!hit.gameObject.transform.IsChildOf(_window.root.transform)) return \"blocked\";"));
    }

    [Test]
    public void DisplayLayout_RebuildsAndMeasuresTheReplacementBeforeTheTransactionCanPublish()
    {
        var navigation = ReadSource("Terminal/TerminalWindowHost.Pages.cs");
        var body = ReadSource("Terminal/Features/StorageTerminal/StorageTerminalView.Body.cs");

        using var assertions = Assert.EnterMultipleScope();
        Assert.That(navigation, Does.Match(@"(?s)transaction\.Abandon\(\(\) => TryDispose\(candidate\)\);.*?if \(proposed\.RefreshLayout\) storage\.PrepareLayoutBody\(\);.*?transaction\.Ready\("));
        Assert.That(body, Does.Match(@"(?s)internal void PrepareLayoutBody\(\).*?foreach \(var _ in BuildBodyControls\(container\)\).*?MeasureBody\(shell, container\);.*?_bodyReady = true;"));
    }

    [Test]
    public void CategoryState_KeepsTheSelectionAcrossNavigationBeforeTheBodyLoads()
    {
        var category = ReadSource("Terminal/Features/CategoryTerminal/CategoryStage.cs");
        Assert.That(category, Does.Contain("new State(_restoredSelection ?? _selection.Selected.ToArray(), _column?.ScrollRow ?? _restoredScroll)"));
    }

    [Test]
    public void Docks_ReuseRailsAcrossPagesAndKeepUnchangedRailsDuringFlyoutUpdates()
    {
        var docks = ReadSource("Terminal/Widgets/DockPresentation.cs");
        var cache = ReadSource("Terminal/Widgets/DockRailCache.cs");
        var rail = ReadSource("Terminal/Widgets/DockRenderer.cs");
        var flyout = ReadSource("Terminal/Widgets/FlyoutRenderer.cs");

        using var assertions = Assert.EnterMultipleScope();
        Assert.That(docks, Does.Match(@"(?s)_rails\.Find\(rail => rail\.Matches\(.*?nextRails\.Add\(current \?\? Rent\(model, locale\)\)"));
        Assert.That(docks, Does.Match(@"(?s)if \(!_rails\.Contains\(rail\)\) PublishRail\(rail\);.*?if \(railsChanged \|\| !ReferenceEquals\(nextFlyout, _flyout\)\) nextFlyout\?\.Publish\(\);.*?if \(!nextRails\.Contains\(rail\)\) _cache\.Return\(rail\);"));
        Assert.That(flyout, Does.Match(@"(?s)internal void Publish\(\).*?SetAsLastSibling\(\);\s*_staging\?\.Show\(\);"));
        Assert.That(docks, Does.Match(@"(?s)transaction\.Own\(docks\.Release\);.*?transaction\.OnPublished\(docks\.KeepRails\);"));
        Assert.That(cache, Does.Match(@"(?s)_parked\.Remove\(node\);.*?rail\.Stage\(\);.*?return rail;"));
        Assert.That(cache, Does.Match(@"(?s)if \(_disposed \|\| !rail\.Cacheable \|\| !rail\.IsAlive\).*?rail\.Park\(\);.*?_parked\.Count <= Capacity.*?oldest\.Value\.Release\(\);"));
        Assert.That(rail, Does.Match(@"(?s)_window\.Rect == window\.Rect.*?_locale == locale && _model\.SameRail\(model\)"));
        Assert.That(rail, Does.Match(@"(?s)void Hide\(\).*?_press = null;.*?void Park\(\).*?_root\.gameObject\.SetActive\(false\);"));
        foreach (var file in new[] { "Terminal/TerminalWindowHost.cs", "NativeMachineHomeHost.cs" })
            Assert.That(ReadSource(file), Does.Match(@"(?s)_host\??\.Close\(\);\s*_dockRails\?\.Dispose\(\);"), file);
    }

    private static string ReadSource(string file)
    {
        var root = typeof(TerminalReturnPresentationTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!;
        return File.ReadAllText(Path.Combine(root, "src", "ProbablyStolen.DigitalStorage.Platform", "Client", file));
    }
}
