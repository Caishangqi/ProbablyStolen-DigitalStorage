using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Registries;

namespace ProbablyStolen.DigitalStorage.Api.Core.Tests;

[TestFixture]
public sealed class TerminalRegistrationValidatorTests
{
    private static readonly TerminalActionAppearance Appearance = new(TerminalActionIcon.Functions, "Example tools");

    [Test]
    public void DeferredRegister_ResolvesNamedGroupAndActionTogetherAtPublication()
    {
        using var owner = new RegistryManager();
        using var declarationsOwner = new RegistryManager();
        using var published = new RegistryManager();
        var registration = new RegistryRegistration(owner);
        var groups = ResourceKey.CreateRegistryKey<TerminalActionGroupDefinition>(Identifier.Parse("digital_storage:terminal_action_group"));
        var actions = ResourceKey.CreateRegistryKey<TerminalActionDefinition>(Identifier.Parse("digital_storage:terminal_action"));
        declarationsOwner.NewRegistry += phase =>
        {
            phase.Create<TerminalActionGroupDefinition>(groups.EntryId);
            phase.Create<TerminalActionDefinition>(actions.EntryId);
        };
        var group = DeferredRegister<TerminalActionGroupDefinition>.Create(registration, groups, "example_mod")
            .Register("tools", () => new TerminalActionGroupDefinition(TerminalRailSide.Right, TerminalActionScope.AllViews,
                20, _ => Appearance));
        var action = DeferredRegister<TerminalActionDefinition>.Create(registration, actions, "example_mod")
            .Register("inspect", () => ForGroup(group.Key.EntryId));
        registration.Close();
        var declarations = declarationsOwner.StageDeclarations();
        owner.StageDeclarations();
        var entries = owner.StageEntries(declarations.ToDictionary(value => value.Id, value => value.ValueType));
        var knownGroups = entries.Where(entry => entry.RegistryId == groups.EntryId).Select(entry => entry.EntryId).ToHashSet();

        Assert.That(TerminalRegistrationValidator.InvalidId(entries.Select(entry => entry.EntryId), "example_mod"), Is.Null);
        Assert.That(TerminalRegistrationValidator.UnknownGroup(entries.Where(entry => entry.RegistryId == actions.EntryId)
            .Select(entry => (TerminalActionDefinition)entry.Value), knownGroups), Is.Null);
        Assert.Throws<InvalidOperationException>(new Action(() => _ = action.Value));
        published.PublishStaged(declarations, entries);
        owner.ReleaseStagedEntries();

        Assert.That(action.Value.Placement.GroupId, Is.EqualTo(group.Key.EntryId));
        Assert.That(published.Get<TerminalActionGroupDefinition>(groups.EntryId).GetRequired(group.Key.EntryId), Is.SameAs(group.Value));
        Assert.That(group.Value.Layout, Is.EqualTo(TerminalActionGroupLayout.Default));
    }

    [Test]
    public void TerminalActionGroupDefinition_RejectsUnknownLayout()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(new Action(() => _ = new TerminalActionGroupDefinition(
            TerminalRailSide.Left, TerminalActionScope.AllViews, 0, _ => Appearance, layout: (TerminalActionGroupLayout)99)));

        Assert.That(error!.ParamName, Is.EqualTo("layout"));
    }

    [TestCase("example_mod:tool", "other_mod:tool", "other_mod:tool")]
    [TestCase("example_mod:tool", "example_mod:tool", "example_mod:tool")]
    public void InvalidId_RejectsAnotherNamespaceAndDuplicatesAcrossTerminalRegistries(string first, string second, string invalid)
    {
        Assert.That(TerminalRegistrationValidator.InvalidId(new[] { Identifier.Parse(first), Identifier.Parse(second) }, "example_mod"),
            Is.EqualTo(Identifier.Parse(invalid)));
    }

    [Test]
    public void UnknownGroup_RejectsDeclarationsLostWhenAnotherOwnerIsExcluded()
    {
        var otherOwnerGroup = Identifier.Parse("other_mod:tools");
        var actions = new[] { ForGroup(TerminalActionGroupDefinition.MoreFunctionsId), ForGroup(otherOwnerGroup) };
        var groups = new HashSet<Identifier> { TerminalActionGroupDefinition.MoreFunctionsId, otherOwnerGroup };
        Assert.That(TerminalRegistrationValidator.UnknownGroup(actions, groups), Is.Null);

        groups.Remove(otherOwnerGroup);
        Assert.That(TerminalRegistrationValidator.UnknownGroup(actions, groups), Is.EqualTo(otherOwnerGroup));
    }

    [Test]
    public void ActionContext_CopiesModuleIdsIntoAReadOnlySnapshot()
    {
        var modules = new[] { "tool_mod.scanner" };
        var context = new TerminalActionContext("storage", null, modules);
        modules[0] = "tool_mod.changed";

        Assert.That(context.InstalledModuleIds.Single(), Is.EqualTo("tool_mod.scanner"));
        Assert.Throws<NotSupportedException>(new Action(() => ((IList<string>)context.InstalledModuleIds)[0] = "tool_mod.changed"));
    }

    private static TerminalActionDefinition ForGroup(Identifier groupId) => new(TerminalActionPlacement.Group(groupId),
        TerminalActionScope.AllViews, 0, _ => Appearance, _ => { });
}
