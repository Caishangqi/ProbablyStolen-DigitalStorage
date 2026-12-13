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
        Assert.That(picker, Does.Match(@"(?s)using var inventory = _storage\.ReadInventory\(\);.*?var options = _draft\.MenuOptions\(snapshot\.Entries\.Select\(entry => entry\.Key\)\.OfType<ItemKey>\(\), _editor\.Config\.Advanced\)"));
        Assert.That(rows, Does.Match(@"(?s)var readInventory = _visibilityDirty && !advanced;.*?if \(readInventory\).*?inventory = _storage.ReadInventory\(\);"));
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
    public void RebuildCards_TransfersInventoryOnlyAfterCandidateFit()
    {
        var source = ReadSource();
        var redraw = Method(source, "RebuildCards");
        Assert.That(redraw, Does.Match(@"(?s)UiStaging.TryReplace.*?inventory = _storage.ReadInventory\(\).*?RestoreRuleScroll\(scroll, offset, null\);.*?\(_inventory, _keys\) = \(inventory, keys!\);.*?_visibilityDirty = _inventory\?\.Snapshot == null;.*?finally.*?inventory\?\.Dispose\(\)"));
        Assert.That(Method(source, "ReleaseInventory"), Does.Contain("_visibilityDirty = true;"));
        Assert.That(Method(source, "Tick"), Does.Match(@"(?s)_redrawCards \|= InventoryKeysChanged\(\).*?if \(RebuildCards.*?_redrawCards = false;.*?else.*?_retryCardsAt ="));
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
        var match = Regex.Match(source, $@"(?ms)^    private (?:void|bool) {name}\([^\n]*\).*?^    \{{.*?^    \}}");
        Assert.That(match.Success, Is.True, name);
        return match.Value;
    }
}
