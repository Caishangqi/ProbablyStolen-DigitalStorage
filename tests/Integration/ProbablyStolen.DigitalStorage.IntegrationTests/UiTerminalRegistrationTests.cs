using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Api.Registries;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class UiTerminalRegistrationTests
{
    [Test]
    public void UiTerminalRegistries_PublishTypedCrossOwnerReferenceAndFreeze()
    {
        using var declarationsOwner = new RegistryManager();
        using var groupsOwner = new RegistryManager();
        using var actionsOwner = new RegistryManager();
        using var published = new RegistryManager();
        var groupsKey = DigitalStorageRegistries.UiTerminalActionGroup;
        var actionsKey = DigitalStorageRegistries.UiTerminalAction;
        declarationsOwner.NewRegistry += phase =>
        {
            phase.Create<UiActionGroupDefinition>(groupsKey.EntryId);
            phase.Create<UiActionDefinition>(actionsKey.EntryId);
        };
        var groupsBatch = new RegistryRegistration(groupsOwner);
        var actionsBatch = new RegistryRegistration(actionsOwner);
        var groups = DeferredRegister<UiActionGroupDefinition>.Create(groupsBatch, groupsKey, "tools_mod");
        var actions = DeferredRegister<UiActionDefinition>.Create(actionsBatch, actionsKey, "scanner_mod");
        var tools = groups.Register("tools", () => new UiActionGroupDefinition(TerminalRailSide.Left,
            UiActionScope.AllViews, 0, _ => new UiActionState(UiActionIcon.Functions, "Tools")));
        UiActionDefinition Scan() => new(UiActionPlacement.Group(tools.Key.EntryId), UiActionScope.AllViews,
            0, _ => new UiActionState(UiActionIcon.Edit, "Scan"), _ => { });
        var scan = actions.Register("scan", Scan);
        groupsBatch.Close();
        actionsBatch.Close();
        var declarations = declarationsOwner.StageDeclarations();
        actionsOwner.StageDeclarations();
        groupsOwner.StageDeclarations();
        var types = declarations.ToDictionary(entry => entry.Id, entry => entry.ValueType);
        var actionEntries = actionsOwner.StageEntries(types);
        var groupEntries = groupsOwner.StageEntries(types);

        published.PublishStaged(declarations, actionEntries.Concat(groupEntries));
        actionsOwner.ReleaseStagedEntries();
        groupsOwner.ReleaseStagedEntries();

        Assert.That(ApiVersion.Major, Is.EqualTo(5));
        Assert.That(ApiVersion.Minor, Is.EqualTo(1));
        Assert.That(DigitalStorageContentKeys.ContentApiMinor, Is.EqualTo(2));
        Assert.That(DigitalStorageRuntimeKeys.RuntimeServiceKey, Is.EqualTo("api.v3"));
        Assert.That(DigitalStorageContentKeys.ContentServiceKey, Is.EqualTo("content.v2"));
        Assert.That(groupsKey.EntryId.ToString(), Is.EqualTo("digital_storage:ui_terminal_action_group"));
        Assert.That(actionsKey.EntryId.ToString(), Is.EqualTo("digital_storage:ui_terminal_action"));
        Assert.That(published.Get<UiActionGroupDefinition>(groupsKey.EntryId).GetRequired(scan.Value.Placement.GroupId!.Value),
            Is.SameAs(tools.Value));
        Assert.Throws<InvalidOperationException>((Action)(() => actions.Register("late", Scan)));
    }
}
