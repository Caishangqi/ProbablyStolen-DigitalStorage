using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using BrewingExpansion.Formal;
using HarmonyLib;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Compat.BrewingExpansion;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

internal sealed class BrewingExpansionManualTests
{
    private const string BrewingManual = "be_brewing_manual";
    private const string HydroponicGuide = "be_brewing_hydroponic_guide";

    [TestCase(BrewingManual, true, true)]
    [TestCase(HydroponicGuide, true, true)]
    [TestCase(BrewingManual, false, false)]
    [TestCase(HydroponicGuide, false, false)]
    [TestCase("other_book", true, false)]
    public void Lookup_UsesOneNativeScanAndKeepsItsListFiltered(string id, bool ownsCell, bool found)
    {
        var cell = CellInventoryFixture.Create();
        cell.Owned = ownsCell;
        Assert.That(CellPages.TryAppendStripPage(cell, PageGeometry.Strip(new BoundingSize(1, 2), 16)), Is.True);
        var page = CellInventoryFixture.Tabs(cell).GetTabInventory(1)!;
        var book = new GameItem(id);
        page.Place(book);
        var store = new PlayerStore();
        var scanCount = 0;
        store.ScanItems = owned =>
        {
            scanCount++;
            var state = StoredItemPresence.BeginPlayerScan(store, owned);
            var items = new List<GameItem> { book };
            StoredItemPresence.FilterPlayerItems(items, null, state);
            Assert.That(items, Is.Empty);
            return items;
        };

        Assert.That(BrewingExpansionPlugin.HasManual(store, true, item => item.identifier == id), Is.EqualTo(found));
        Assert.That(scanCount, Is.EqualTo(1));
        Assert.That(book.parentInventory, Is.SameAs(page));
        Assert.That(store.FindAllItem(), Is.Empty);
    }

    [Test]
    public void Lookup_VisibleManual_DoesNotTestStoredOrLaterItems()
    {
        var cell = CellInventoryFixture.Create();
        Assert.That(CellPages.TryAppendStripPage(cell, PageGeometry.Strip(new BoundingSize(1, 2), 16)), Is.True);
        var stored = new GameItem(BrewingManual);
        CellInventoryFixture.Tabs(cell).GetTabInventory(1)!.Place(stored);
        var visible = new GameItem(BrewingManual);
        var store = new PlayerStore();
        store.ScanItems = owned =>
        {
            var state = StoredItemPresence.BeginPlayerScan(store, owned);
            var items = new List<GameItem> { stored, new("later") };
            StoredItemPresence.FilterPlayerItems(items, null, state);
            // A later postfix can add an item to the list the caller receives.
            items.Insert(0, visible);
            return items;
        };
        var tested = new List<GameItem>();

        Assert.That(BrewingExpansionPlugin.HasManual(store, true, item =>
        {
            tested.Add(item);
            return item.identifier == BrewingManual;
        }), Is.True);
        Assert.That(tested, Is.EqualTo(new[] { visible }));
    }

    [Test]
    public void Lookup_NestedScanOnSameStore_UsesOuterScanOnly()
    {
        var cell = CellInventoryFixture.Create();
        Assert.That(CellPages.TryAppendStripPage(cell, PageGeometry.Strip(new BoundingSize(1, 2), 16)), Is.True);
        var stored = new GameItem(BrewingManual);
        CellInventoryFixture.Tabs(cell).GetTabInventory(1)!.Place(stored);
        var store = new PlayerStore();
        var scans = 0;
        store.ScanItems = owned =>
        {
            var state = StoredItemPresence.BeginPlayerScan(store, owned);
            var items = new List<GameItem>();
            if (scans++ == 0)
            {
                Assert.That(store.FindAllItem(), Is.Empty);
                items.Add(stored);
            }
            else
            {
                Assert.That(state, Is.Null);
            }

            StoredItemPresence.FilterPlayerItems(items, null, state);
            return items;
        };

        Assert.That(BrewingExpansionPlugin.HasManual(store, true, item => item.identifier == BrewingManual), Is.True);
        Assert.That(scans, Is.EqualTo(2));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Rewrite_OnlyReplacesTheUniqueOwnedItemCheck(bool ambiguous)
    {
        var owner = AccessTools.Method(typeof(BrewingExpansionManualTests), nameof(Target));
        var any = ((Func<IEnumerable<GameItem>, Func<GameItem, bool>, bool>)Enumerable.Any).Method;
        var predicate = AccessTools.Method(typeof(CapturedManual), nameof(CapturedManual.Matches));
        var code = ManualCheckInstructions.Create(predicate);
        code.Insert(0, new CodeInstruction(OpCodes.Call, any));

        if (ambiguous)
        {
            Assert.Throws<InvalidOperationException>((Action)(() => BrewingExpansionPlugin.Rewrite(code.Concat(code), owner)));
            return;
        }

        var rewritten = BrewingExpansionPlugin.Rewrite(code, owner).ToArray();
        Assert.That(rewritten[0].Calls(any), Is.True);
        Assert.That(rewritten[2].opcode, Is.EqualTo(OpCodes.Nop));
        Assert.That(((MethodInfo)rewritten[6].operand!).Name, Is.EqualTo(nameof(BrewingExpansionPlugin.HasManual)));
    }

    private static void Target() { }

    private sealed class CapturedManual
    {
        internal bool Matches(GameItem item) => item.identifier == BrewingManual;
    }
}
