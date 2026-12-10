using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Registries;

namespace ProbablyStolen.DigitalStorage.Api.Core.Tests;

[TestFixture]
public sealed class UiActionRegistrationValidatorTests
{
    private static readonly UiActionState State = new(UiActionIcon.Functions, "Example tools");

    [Test]
    public void DeferredRegister_ResolvesNamedGroupAndActionTogetherAtPublication()
    {
        using var owner = new RegistryManager();
        using var declarationsOwner = new RegistryManager();
        using var published = new RegistryManager();
        var registration = new RegistryRegistration(owner);
        var groups = ResourceKey.CreateRegistryKey<UiActionGroupDefinition>(Identifier.Parse("digital_storage:ui_terminal_action_group"));
        var actions = ResourceKey.CreateRegistryKey<UiActionDefinition>(Identifier.Parse("digital_storage:ui_terminal_action"));
        declarationsOwner.NewRegistry += phase =>
        {
            phase.Create<UiActionGroupDefinition>(groups.EntryId);
            phase.Create<UiActionDefinition>(actions.EntryId);
        };
        var group = DeferredRegister<UiActionGroupDefinition>.Create(registration, groups, "example_mod")
            .Register("tools", () => new UiActionGroupDefinition(TerminalRailSide.Right, UiActionScope.AllViews,
                20, _ => State));
        var action = DeferredRegister<UiActionDefinition>.Create(registration, actions, "example_mod")
            .Register("inspect", () => ForGroup(group.Key.EntryId));
        registration.Close();
        var declarations = declarationsOwner.StageDeclarations();
        owner.StageDeclarations();
        var entries = owner.StageEntries(declarations.ToDictionary(value => value.Id, value => value.ValueType));
        var knownGroups = entries.Where(entry => entry.RegistryId == groups.EntryId).Select(entry => entry.EntryId).ToHashSet();

        Assert.That(UiActionRegistrationValidator.InvalidId(entries.Select(entry => entry.EntryId), "example_mod"), Is.Null);
        Assert.That(UiActionRegistrationValidator.UnknownGroup(entries.Where(entry => entry.RegistryId == actions.EntryId)
            .Select(entry => (UiActionDefinition)entry.Value), knownGroups), Is.Null);
        Assert.Throws<InvalidOperationException>(new Action(() => _ = action.Value));
        published.PublishStaged(declarations, entries);
        owner.ReleaseStagedEntries();

        Assert.That(action.Value.Placement.GroupId, Is.EqualTo(group.Key.EntryId));
        Assert.That(published.Get<UiActionGroupDefinition>(groups.EntryId).GetRequired(group.Key.EntryId), Is.SameAs(group.Value));
        Assert.That(group.Value.Layout, Is.EqualTo(UiActionGroupLayout.Default));
        Assert.Throws<InvalidOperationException>((Action)(() => published.Get<UiActionDefinition>(actions.EntryId)
            .Register(Identifier.Parse("example_mod:late"), ForGroup(group.Key.EntryId))));
    }

    [Test]
    public void GroupDefinition_RejectsUnknownLayout()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(new Action(() => _ = new UiActionGroupDefinition(
            TerminalRailSide.Left, UiActionScope.AllViews, 0, _ => State, layout: (UiActionGroupLayout)99)));

        Assert.That(error!.ParamName, Is.EqualTo("layout"));
    }

    [TestCase("example_mod:tool", "other_mod:tool", "other_mod:tool")]
    [TestCase("example_mod:tool", "example_mod:tool", "example_mod:tool")]
    public void InvalidId_RejectsAnotherNamespaceAndDuplicatesAcrossTerminalRegistries(string first, string second, string invalid)
    {
        Assert.That(UiActionRegistrationValidator.InvalidId(new[] { Identifier.Parse(first), Identifier.Parse(second) }, "example_mod"),
            Is.EqualTo(Identifier.Parse(invalid)));
    }

    [Test]
    public void UnknownGroup_RejectsDeclarationsLostWhenAnotherOwnerIsExcluded()
    {
        var otherOwnerGroup = Identifier.Parse("other_mod:tools");
        var actions = new[] { ForGroup(UiActionGroupDefinition.MoreFunctionsId), ForGroup(otherOwnerGroup) };
        var groups = new HashSet<Identifier> { UiActionGroupDefinition.MoreFunctionsId, otherOwnerGroup };
        Assert.That(UiActionRegistrationValidator.UnknownGroup(actions, groups), Is.Null);

        groups.Remove(otherOwnerGroup);
        Assert.That(UiActionRegistrationValidator.UnknownGroup(actions, groups), Is.EqualTo(otherOwnerGroup));
    }

    [Test]
    public void ActionContext_CopiesModuleIdsIntoAReadOnlySnapshot()
    {
        var modules = new[] { "tool_mod.scanner" };
        var context = new UiActionContext("storage", "tools.details", 2, modules);
        modules[0] = "tool_mod.changed";

        Assert.That(context.ScreenDepth, Is.EqualTo(2));
        Assert.That(context.InstalledModuleIds.Single(), Is.EqualTo("tool_mod.scanner"));
        Assert.Throws<NotSupportedException>(new Action(() => ((IList<string>)context.InstalledModuleIds)[0] = "tool_mod.changed"));
    }

    private static UiActionDefinition ForGroup(Identifier groupId) => new(UiActionPlacement.Group(groupId),
        UiActionScope.AllViews, 0, _ => State, _ => { });
}
