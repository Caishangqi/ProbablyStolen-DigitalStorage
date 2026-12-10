using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace ProbablyStolen.DigitalStorage.ArchitectureTests;

[TestFixture]
public sealed class StorageTerminalViewTests
{
    [Test]
    public void PollInventory_NetworkHintOnlyResetsAfterBaselineChanges()
    {
        var view = ReadSource("StorageTerminalView.cs");
        var firstLoad = ReadSource("StorageTerminalView.FirstLoad.cs");
        var resume = Method(view, "private void StartInventory");
        var poll = Method(view, "private void PollInventory");
        var check = Method(firstLoad, "private void CheckNetwork");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(resume, Does.Match(@"(?s)if \(change\.Reason is NetworkChangeReason\.ConfigChanged or NetworkChangeReason\.ItemMetadataChanged\)\s*\{.*?_resetInventory = true;\s*\}\s*else _checkNetwork = true;"));
        Assert.That(check, Does.Contain("(_inventory ?? _loadingInventory)?.HasNetworkChanged() == true"));
        Assert.That(poll, Does.Match(@"(?s)CheckNetwork\(\);\s*if \(_resetInventory\)\s*\{[^}]*CancelDrag\(\);\s*BeginFirstLoad\(\);"));
    }

    [Test]
    public void Release_PendingNetworkCheckBlocksCommitWithoutEndingAnIdleSelection()
    {
        var view = ReadSource("StorageTerminalView.cs");
        var firstLoad = ReadSource("StorageTerminalView.FirstLoad.cs");
        var gesture = Method(view, "private bool HandleDragGesture");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(firstLoad, Does.Contain("AcceptsContentCommit() => !_checkNetwork && AcceptsContentInput();"));
        Assert.That(firstLoad, Does.Match(@"AcceptsContentInput\(\) =>[^;]+Window\.IsVisible && _host\.IsCurrentSession\(\);"));
        Assert.That(firstLoad, Does.Not.Match(@"AcceptsContentInput\(\) =>[^;]*_checkNetwork"));
        Assert.That(gesture, Does.Match(@"(?s)case PointerGesturePhase\.Release when gesture\.Button == GestureButton\.Primary:\s*if \(!AcceptsContentCommit\(\)\)\s*\{\s*controller\.Cancel\(\);\s*NotifySelectionChanged\(\);\s*return true;\s*\}\s*if \(controller\.Phase"));
        Assert.That(gesture, Does.Contain("if (AcceptsContentCommit()) commit();"));
        foreach (var action in new[] { "Extract", "StoreSelection", "StoreSingle" })
            Assert.That(Method(view, "private void " + action), Does.Contain("if (!AcceptsContentCommit()) return;"));
    }

    private static string ReadSource(string file)
    {
        var root = typeof(StorageTerminalViewTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!;
        return File.ReadAllText(Path.Combine(root, "src", "ProbablyStolen.DigitalStorage.Platform", "Client", "Terminal",
            "Features", "StorageTerminal", file));
    }

    private static string Method(string source, string signature)
    {
        var match = Regex.Match(source, $@"(?ms)^    {Regex.Escape(signature)}\([^\n]*\).*?^    \{{.*?^    \}}");
        Assert.That(match.Success, Is.True, signature);
        return match.Value;
    }
}
