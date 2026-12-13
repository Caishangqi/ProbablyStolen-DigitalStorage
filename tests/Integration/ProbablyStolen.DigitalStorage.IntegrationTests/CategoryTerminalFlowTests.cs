using ProbablyStolen.DigitalStorage.Client.Ui;
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Stacking;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Stacking;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

/// <summary>
/// The category terminal across window lifetimes with the real registry, host, handler, bar, category domain, stacking
/// projector and storage screen; only the item tags, the global config and the Unity view are memory doubles. Proves
/// client collaboration only, not native UI, input or save behaviour.
/// </summary>
[TestFixture]
public sealed class CategoryTerminalFlowTests
{
    private readonly List<string> _log = new();
    private readonly List<string> _modules = new();
    private TerminalRegistry _registry = null!;

    [SetUp]
    public void Compose()
    {
        _log.Clear();
        _modules.Clear();
        _registry = new TerminalRegistry(new MemoryConfig(), _log.Add);
        StorageTerminalFeature.Register(_registry, _ => "storage-view");
        ModulesFeature.Register(_registry, context => context.Commands.PushScreen(new NamedScreen("modules-screen")));
        CategoryTerminalFeature.Register(_registry, _ => "storage-view", _ => new NoStage(),
            _ => new NamedScreen(CategoryTerminalFeature.ConfigScreenId));
        _registry.Freeze();
    }

    [Test]
    public void InstalledModule_SwitchesToTheCategoryViewAndKeepsItAfterReopening()
    {
        var item = new MemoryItem();
        _modules.Add(CategoryTerminalModule.ModuleId);
        var first = Open(item, out var view);

        Choose(first, CategoryTerminalFeature.TerminalName);
        Assert.That(view.Shown, Is.EqualTo(CategoryTerminalFeature.TerminalName));
        Assert.That(Ids(first), Does.Contain(CategoryTerminalFeature.ConfigActionId));
        first.Close();

        var second = Open(item, out var reopened);
        Assert.That(second.CurrentTerminal, Is.EqualTo(CategoryTerminalFeature.TerminalName));
        Assert.That(reopened.Shown, Is.EqualTo(CategoryTerminalFeature.TerminalName));
    }

    [Test]
    public void RemovedModule_FallsBackWithoutRewritingAndReturnsOnceInstalledAgain()
    {
        var item = new MemoryItem();
        _modules.Add(CategoryTerminalModule.ModuleId);
        var host = Open(item, out _);
        Choose(host, CategoryTerminalFeature.TerminalName);
        var written = item.Written.Count;

        _modules.Clear();
        host.Invalidate();
        Assert.That(host.CurrentTerminal, Is.EqualTo(TerminalRegistry.StorageTerminalName));
        Assert.That(Ids(host), Does.Not.Contain(CategoryTerminalFeature.ConfigActionId));
        host.Close();
        Assert.That(item.Written, Has.Count.EqualTo(written), "Falling back does not rewrite the stored view.");
        Assert.That(item.Value, Is.EqualTo(CategoryTerminalFeature.TerminalName));

        _modules.Add(CategoryTerminalModule.ModuleId);
        Assert.That(Open(item, out _).CurrentTerminal, Is.EqualTo(CategoryTerminalFeature.TerminalName));
    }

    [Test]
    public void SavedCategories_AreReadBackByTheNextWindow()
    {
        var data = new MemoryData();
        var editor = new CategoryConfigEditor(new CategoryConfigStore(data));
        var id = editor.Add(number => "Category " + number)!;
        editor.Rename(id, "Medicine");
        editor.SaveRule(id, TypeRule(editor.NewRule(id)!, "MEDICAL"));

        var reopened = new CategoryConfigStore(data).Read();

        Assert.That(reopened.Status, Is.EqualTo(TerminalCategoryReadStatus.Ok));
        var category = reopened.Config!.Categories.Single();
        Assert.That(category.Name, Is.EqualTo("Medicine"));
        Assert.That(new CategoryPartitionList(new[] { category }).IsListed(Bottle(9)), Is.True);
    }

    [Test]
    public void DamagedTag_IsKeptAsWrittenAndRefusesEdits()
    {
        var data = new MemoryData();
        data.Values[CategoryTerminalModule.ConfigTag] = "categories\t1\ncategory\tc1\t!!\t!!";
        var editor = new CategoryConfigEditor(new CategoryConfigStore(data));

        Assert.That(editor.IsEditable, Is.False);
        Assert.That(editor.Add(number => "Category " + number), Is.Null);
        Assert.That(editor.MessageKey, Is.EqualTo(CategoryConfigEditor.ReadOnlyKey));
        Assert.That(data.Values[CategoryTerminalModule.ConfigTag], Is.EqualTo("categories\t1\ncategory\tc1\t!!\t!!"));
    }

    [Test]
    public void Presentation_FiltersByCategoryBeforeStackingAndSearch()
    {
        var stacking = new MemoryData();
        stacking.Values[StackingModule.ConfigTag] = StackingConfigCodec.Encode(new StackingConfig(new[]
        {
            new StackingItemRule("water_tablet_container", true, new[]
            {
                new StackingRule(StackingFieldCatalog.ContainerContent, StackingMode.Ignore),
                new StackingRule(StackingFieldCatalog.AppraisedValue, StackingMode.Ignore)
            })
        }));
        var context = new TerminalContext(new[] { StackingModule.ModuleId }, false, CategoryTerminalFeature.TerminalName,
            new NoCommands(), new object(), stacking);
        var projector = new StackingProjector(_ => { }, () => false);
        var full = Bottle(9);
        var empty = Bottle(0);
        var bread = Typed("bread", "FOOD");
        var repo = new Repo();
        repo.HandleUpdate(true, new[] { Update(1, full, 4), Update(2, empty, 2), Update(3, bread, 5) });
        var medical = new CategoryPartitionList(new[] { TerminalCategory.BuiltIn("MEDICAL") });

        repo.SetPlan(new StorageViewPlan(entry => medical.IsListed(entry.Item),
            entries => projector.Project(entries, context, EntryAttributes.Empty)));

        var group = repo.GetView().Single();
        Assert.That(group.Members.Select(member => member.Key), Is.EquivalentTo(new[] { full, empty }));
        Assert.That(group.Total, Is.EqualTo(6), "The group counts only listed members.");
        var screen = new StorageScreen();
        screen.SetEntriesInOrder(repo.GetView());
        Assert.That(screen.HasSearchResults("tablet"), Is.True);
        Assert.That(screen.HasSearchResults("bread"), Is.False, "Search never finds what the categories hid.");

        repo.SetPlan(new StorageViewPlan(null, entries => projector.Project(entries, context, EntryAttributes.Empty)));
        Assert.That(repo.GetView(), Has.Count.EqualTo(2), "Without a selection the grid shows the storage view again.");
    }

    private TerminalHost Open(MemoryItem item, out MemoryHostView view)
    {
        view = new MemoryHostView();
        var handler = new UniversalTerminalHandler(_registry, item, _log.Add);
        var docks = new UiDockModel(_registry, handler, _log.Add);
        var host = new TerminalHost(_registry, handler, docks, view, () => _modules.ToArray(), () => false, _log.Add,
            new object(), new MemoryData());
        host.Open();
        return host;
    }

    private static void Choose(TerminalHost host, string terminalName)
    {
        host.Docks.Press(TerminalRailSide.Left, host.Context, UiDockModel.ViewChooserId, false);
        host.Docks.Select(host.Context, host.Docks.OpenFlyout!, terminalName);
    }

    private static UiDockSnapshot LeftDock(TerminalHost host) =>
        host.Docks.Project(host.Context).Single(dock => dock.Side == TerminalRailSide.Left);

    private static string[] Ids(TerminalHost host) => LeftDock(host).Entries.Select(button => button.Id).ToArray();

    private static PartitionRule TypeRule(PartitionRule rule, string type) => rule.With(conditions: new[]
    {
        new PartitionCondition(PartitionFieldRegistry.Type, PartitionOperator.Contains, PartitionValue.Of(type))
    });

    private static ItemKey Typed(string identifier, params string[] types) =>
        CanonicalIdentityEncoder.Encode(new CanonicalIdentityInput(identifier, types, Array.Empty<CanonicalIdentityTag>(),
            Array.Empty<CanonicalIdentityFeature>()));

    // A medical bottle holding some tablets: bottles differ only in content and value.
    private static ItemKey Bottle(int tablets)
    {
        var children = Enumerable.Range(0, tablets).Select(index => new CanonicalIdentityChild(
            new CanonicalIdentityInput("water_tablet", Array.Empty<string>(), Array.Empty<CanonicalIdentityTag>(),
                Array.Empty<CanonicalIdentityFeature>(), unitValue: 6),
            1, new CanonicalIdentityShape(0, index, 1, 1, false, 0, 0, new byte[] { 0 }),
            new CanonicalIdentityShape(0, index, 1, 1, false, 0, 0, new byte[] { 0 }))).ToArray();
        return CanonicalIdentityEncoder.Encode(new CanonicalIdentityInput("water_tablet_container", new[] { "MEDICAL" },
            Array.Empty<CanonicalIdentityTag>(), Array.Empty<CanonicalIdentityFeature>(), unitValue: 1,
            contentWindow: CanonicalIdentityNode.Window(new[]
            {
                CanonicalIdentityNode.Grid(new CanonicalIdentityShape(0, 0, 1, 9, false, 0, 0, new byte[9]), children)
            })));
    }

    private static GridInventoryEntry Update(long serial, ItemKey key, long amount) =>
        new(serial, key, amount, displayName: key.Identifier.Replace('_', ' '), spriteKey: "items|unknown");

    private sealed class NoStage : IStorageStage
    {
        public bool IsActive(TerminalContext context) => false;

        public void Dispose()
        {
        }
    }

    private sealed class NamedScreen : ITerminalScreen
    {
        public NamedScreen(string screenId) => ScreenId = screenId;

        public string ScreenId { get; }
    }

    private sealed class NoCommands : ITerminalCommands
    {
        public void PushScreen(ITerminalScreen screen) { }
        public void PopScreen() { }
        public void PopToView() { }
        public void ClearSelection() { }
        public void ShowMessage(string textKey) { }
        public void StoreState() { }
        public void Switch(string terminalName) { }
        public void ChangeViewSize(TerminalSize size, Action save) { }

        public void NotifySettingChanged(string settingName) { }
    }

    private sealed class MemoryConfig : IConfigManager
    {
        private readonly Dictionary<string, object> _values = new();

        public T GetSetting<T>(Setting<T> setting) where T : struct, Enum =>
            _values.TryGetValue(setting.Name, out var value) ? (T)value : setting.Values[0];

        public void PutSetting<T>(Setting<T> setting, T value) where T : struct, Enum => _values[setting.Name] = value;
    }

    private sealed class MemoryItem : ICurrentTerminalStore
    {
        public string? Value { get; private set; }

        public List<string> Written { get; } = new();

        public string? Read() => Value;

        public void Write(string terminalName)
        {
            Written.Add(terminalName);
            Value = terminalName;
        }
    }

    private sealed class MemoryData : ITerminalFeatureData
    {
        internal Dictionary<string, string> Values { get; } = new();

        public string? Read(string key) => Values.TryGetValue(key, out var value) ? value : null;

        public bool TryWrite(string key, string value)
        {
            Values[key] = value;
            return true;
        }
    }

    private sealed class MemoryHostView : ITerminalPagePresenter
    {
        public string? Shown { get; private set; }

        public bool IsSessionCurrent => true;

        public IUiPreparedPage? Prepare(UiPageSnapshot? current, UiPageSnapshot proposed, object? state)
        {
            if (proposed.Screens.Count > (current?.Screens.Count ?? 0) && !OpenScreen(proposed.TopScreen!, current?.TopScreen))
                return null;
            var transaction = new UiBuildTransaction(proposed.Identity, _ => { });
            transaction.Ready(() => { }, () =>
            {
                if (proposed.Terminal != current?.Terminal) ShowTerminal(proposed.Terminal, state);
                if (current != null && current.Screens.Count > proposed.Screens.Count) CloseScreen(current.TopScreen!, proposed.TopScreen);
                RefreshButtons();
            });
            return transaction;
        }

        public bool ShowTerminal(TerminalDefinition terminal, object? state)
        {
            Shown = terminal.TerminalName;
            return true;
        }

        public object? StoreState() => null;

        public IReadOnlyList<DisplayEntry> Selection => Array.Empty<DisplayEntry>();

        public void ClearSelection()
        {
        }

        public void ShowMessage(string textKey)
        {
        }

        public bool OpenScreen(ITerminalScreen screen, ITerminalScreen? covered) => true;

        public void CloseScreen(ITerminalScreen screen, ITerminalScreen? revealed)
        {
        }

        public void RefreshButtons()
        {
        }

        public void SettingChanged(string settingName)
        {
        }
    }
}
