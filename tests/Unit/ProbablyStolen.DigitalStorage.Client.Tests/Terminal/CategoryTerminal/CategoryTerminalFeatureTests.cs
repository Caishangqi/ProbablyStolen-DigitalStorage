using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Stacking;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.TerminalStyle;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using static ProbablyStolen.DigitalStorage.Client.Tests.Terminal.TerminalFixtures;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal.CategoryTerminal;

[TestFixture]
public sealed class CategoryTerminalFeatureTests
{
    private const string Stacking = "stacking-like";
    private readonly List<string> _log = new();
    private TerminalRegistry _registry = null!;
    private UiDockModel _bar = null!;

    [SetUp]
    public void Build()
    {
        _log.Clear();
        _registry = new TerminalRegistry(new MemoryConfig(), _log.Add);
        StorageTerminalFeature.Register(_registry, _ => "storage-view");
        ModulesFeature.Register(_registry, context => context.Commands.PushScreen(new TestScreen("modules-screen")));
        TerminalStyleFeature.Register(_registry);
        // Shaped like the stacking button: a storage-view button at order 20, shown while its module is installed.
        _registry.AddAction(new UiDockAction(Stacking, 20, UiActionPlacement.Rail(TerminalRailSide.Left),
            UiActionScope.View(TerminalRegistry.StorageTerminalName), StackingModule.IsInstalled, _ => Appearance,
            _ => { }));
        CategoryTerminalFeature.Register(_registry, _ => "category-view", _ => new NoStage(),
            _ => new TestScreen(CategoryTerminalFeature.ConfigScreenId));
        _registry.Freeze();
        _bar = new UiDockModel(_registry, new UniversalTerminalHandler(_registry, new MemoryStore(), _log.Add), _log.Add);
    }

    [Test]
    public void View_ExtendsStorageAndComesAfterIt()
    {
        var view = _registry.Find(CategoryTerminalFeature.TerminalName)!;

        Assert.That(view.BaseTerminal, Is.EqualTo(TerminalRegistry.StorageTerminalName));
        Assert.That(view.IconKey, Is.EqualTo("button_terminal_category"));
        Assert.That(_registry.StorageTerminal.IconKey, Is.EqualTo("button_terminal_storage"));
        Assert.That(_registry.Terminals.Select(terminal => terminal.TerminalName),
            Is.EqualTo(new[] { TerminalRegistry.StorageTerminalName, CategoryTerminalFeature.TerminalName }));
    }

    [Test]
    public void Stage_RunsInTheCategoryViewOnly()
    {
        var provider = _registry.StorageStages.Single(stage => stage.Id == CategoryTerminalFeature.StageId);

        Assert.That(_registry.CoversView(provider.Scope, CategoryTerminalFeature.TerminalName), Is.True);
        Assert.That(_registry.CoversView(provider.Scope, TerminalRegistry.StorageTerminalName), Is.False);
    }

    [Test]
    public void WithoutTheModule_OnlyTheStorageViewShowsAndNoSwitchButton()
    {
        var ids = Ids(Context());

        Assert.That(ids, Does.Not.Contain(UiDockModel.ViewChooserId));
        Assert.That(ids, Does.Not.Contain(CategoryTerminalFeature.ConfigActionId));
    }

    [Test]
    public void WithTheModule_TheSwitchButtonAppears()
    {
        Assert.That(Ids(Context(modules: CategoryTerminalModule.ModuleId)).Last(), Is.EqualTo(UiDockModel.ViewChooserId));
    }

    [Test]
    public void CategoryView_InheritsStorageButtonsThenAddsItsOwn()
    {
        var category = Context(CategoryTerminalFeature.TerminalName, modules: CategoryTerminalModule.ModuleId);
        var withStacking = Context(CategoryTerminalFeature.TerminalName,
            modules: new[] { CategoryTerminalModule.ModuleId, StackingModule.ModuleId });

        Assert.That(Ids(category), Is.EqualTo(new[]
        {
            ModulesFeature.ActionId, TerminalStyleFeature.SettingName, StorageTerminalFeature.SortByName,
            StorageTerminalFeature.SortDirectionName, CategoryTerminalFeature.ConfigActionId, UiDockModel.ViewChooserId
        }));
        Assert.That(Ids(withStacking), Is.EqualTo(new[]
        {
            ModulesFeature.ActionId, TerminalStyleFeature.SettingName, StorageTerminalFeature.SortByName,
            StorageTerminalFeature.SortDirectionName, Stacking, CategoryTerminalFeature.ConfigActionId,
            UiDockModel.ViewChooserId
        }));
    }

    [Test]
    public void StorageView_KeepsItsButtons()
    {
        Assert.That(Ids(Context(modules: CategoryTerminalModule.ModuleId)), Is.EqualTo(new[]
        {
            ModulesFeature.ActionId, TerminalStyleFeature.SettingName, StorageTerminalFeature.SortByName,
            StorageTerminalFeature.SortDirectionName, UiDockModel.ViewChooserId
        }));
    }

    [Test]
    public void ConfigButton_OpensTheCategoryPage()
    {
        var commands = new RecordingCommands();
        _bar.Press(TerminalRailSide.Left, Context(CategoryTerminalFeature.TerminalName, commands: commands, modules: CategoryTerminalModule.ModuleId),
            CategoryTerminalFeature.ConfigActionId, false);

        Assert.That(commands.Calls, Is.EqualTo(new[] { "screen:" + CategoryTerminalFeature.ConfigScreenId }));
    }

    [TestCase(CategoryTerminalFeature.ConfigScreenId)]
    [TestCase(CategoryTerminalFeature.EditScreenId)]
    public void EachPage_HasABackButtonOnTheLeftDock(string screenId)
    {
        var context = ScreenContext(screenId, 1, CategoryTerminalFeature.TerminalName);

        Assert.That(Ids(context), Is.EqualTo(new[] { ScreenBackButton.ActionIdFor(screenId) }));
        Assert.That(Rail(_bar, context, TerminalRailSide.Left).TitleKey, Is.EqualTo(StorageTerminalFeature.RightDockTitleKey));
    }

    [Test]
    public void ModuleCheck_LooksForTheInstalledModuleOnly()
    {
        Assert.That(CategoryTerminalModule.IsInstalled(Context(modules: StackingModule.ModuleId)), Is.False);
        Assert.That(CategoryTerminalModule.IsInstalled(Context(modules: new[] { StackingModule.ModuleId, CategoryTerminalModule.ModuleId })),
            Is.True);
    }

    private string[] Ids(TerminalContext context) => Rail(_bar, context, TerminalRailSide.Left).Entries.Select(button => button.Id).ToArray();

    private sealed class NoStage : IStorageStage
    {
        public bool IsActive(TerminalContext context) => false;

        public void Dispose()
        {
        }
    }
}
