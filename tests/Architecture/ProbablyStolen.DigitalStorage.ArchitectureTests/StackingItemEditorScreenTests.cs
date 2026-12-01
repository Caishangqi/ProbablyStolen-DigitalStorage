using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace ProbablyStolen.DigitalStorage.ArchitectureTests;

[TestFixture]
public sealed class StackingItemEditorScreenTests
{
    [Test]
    public void OpenFieldPicker_AdvancedReadsCurrentKeysWithoutAnIdleRead()
    {
        var source = ReadSource();
        var picker = Method(source, "OpenFieldPicker");
        var rows = Method(source, "RebuildCards");
        var tick = Method(source, "Tick");

        using var scope = Assert.EnterMultipleScope();
        Assert.That(picker, Does.Match(@"(?s)using var inventory = StackingPageText\.ReadInventory\(Window, _storage\);.*?var options = _draft\.MenuOptions\(snapshot\.Entries\.Select\(entry => entry\.Key\), _editor\.Config\.Advanced\)"));
        Assert.That(rows, Does.Contain("if (_visibilityDirty && !_editor.Config.Advanced) ReadInventory();"));
        Assert.That(tick, Does.Contain("!_editor.Config.Advanced"));
    }

    [Test]
    public void OpenFieldPicker_RequiresCompleteOnlineInventoryBeforeListingAbsentFields()
    {
        var picker = Method(ReadSource(), "OpenFieldPicker");
        Assert.That(picker, Does.Match(
            @"(?s)if \(inventory\?\.Snapshot is not \{ Online: true, StorageUnavailable: false \} snapshot\)\s*\{\s*_dropdown\.Close\(\);\s*_status\?\.SetText\(text\.Get\(""stacking_fields_unverified""\)\);\s*return;\s*\}[^}]*?_draft\.MenuOptions\("));
    }

    [Test]
    public void ReadInventory_FailedOrObsoleteReadLeavesBasicKeysRetryable()
    {
        var source = ReadSource();
        Assert.That(Method(source, "ReadInventory"), Does.Match(
            @"(?s)ReleaseInventory\(\);.*?if \(_inventory\?\.Snapshot is not \{ \} snapshot\) return;.*?_visibilityDirty = false;"));
        Assert.That(Method(source, "ReleaseInventory"), Does.Contain("_visibilityDirty = true;"));
        Assert.That(Method(source, "RebuildCards"), Does.Contain("if (_visibilityDirty && !_editor.Config.Advanced) ReadInventory();"));
    }

    private static string ReadSource()
    {
        var root = typeof(StackingItemEditorScreenTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!;
        return File.ReadAllText(Path.Combine(root, "src", "ProbablyStolen.DigitalStorage.Platform", "Client", "Terminal",
            "Features", "Stacking", "StackingItemEditorScreen.cs"));
    }

    private static string Method(string source, string name)
    {
        var match = Regex.Match(source, $@"(?ms)^    private void {name}\([^\n]*\).*?^    \{{.*?^    \}}");
        Assert.That(match.Success, Is.True, name);
        return match.Value;
    }
}
