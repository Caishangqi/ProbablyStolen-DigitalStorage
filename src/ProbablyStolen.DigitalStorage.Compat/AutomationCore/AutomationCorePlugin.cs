using System;
using System.Collections.Generic;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Registries;

namespace ProbablyStolen.DigitalStorage.Compat.AutomationCore;

/// <summary>
/// Stores stacks from the warehouses Automation Core manages one unit at a time. Those stacks hold items the game
/// itself never stacks, so a whole stack in a cell would fit no ordinary inventory on its way out.
/// </summary>
[IntegrationPlugin]
public sealed class AutomationCorePlugin : IntegrationPlugin
{
    private const string ModId = "automation_core";
    private const string ScopePath = "warehouse_stacks";
    private Func<AutomationInventoryRules>? _createRules;

    /// <inheritdoc />
    public override string PluginUid => "digital_storage:automation_core";

    /// <inheritdoc />
    public override string RequiredModId => ModId;

    /// <inheritdoc />
    public override IReadOnlyCollection<string> VerifiedVersions { get; } = Array.AsReadOnly(new[] { "0.2.8" });

    /// <inheritdoc />
    public override string SettingSectionKey => "integration_automation_core_section";

    /// <inheritdoc />
    public override string SettingLabelKey => "integration_automation_core_label";

    /// <inheritdoc />
    public override string SettingTooltipKey => "integration_automation_core_tooltip";

    /// <inheritdoc />
    public override void RegisterContent(IContentRegistrationBatch batch)
    {
        // The warehouses are plain native scroll grids, so the machines that own them are the only safe selector.
        DeferredRegister<InventoryScope>.Create(batch.Registries, DigitalStorageRegistries.InventoryScope, ModId)
            .Register(ScopePath, () => new InventoryScope(PluginUid, owningItemIds: new[]
            {
                "wine_automation.brewer", "automatic_chemistry_machine.synthesizer", "ha_hydroponic_machine"
            }));
        DeferredRegister<InventoryTargetPolicy>.Create(batch.Registries, DigitalStorageRegistries.InventoryTargetPolicy, ModId)
            .Register(ScopePath, () => new InventoryTargetPolicy(CreateRules));
        DeferredRegister<InventoryTransferPolicy>.Create(batch.Registries, DigitalStorageRegistries.InventoryTransferPolicy, ModId)
            .Register(ScopePath, () => new InventoryTransferPolicy(CreateRules));
    }

    private AutomationInventoryRules CreateRules() =>
        (_createRules ?? throw new InvalidOperationException("Automation Core stacking members are unavailable."))();

    /// <inheritdoc />
    public override void Register(IIntegrationRegistration registration)
    {
        _createRules = null;
        var registered = MemberBinding.Bind<Func<GameInventory, bool>>(AccessTools.Method("AutomationCore.AutomationStacking:IsRegisteredGrid"), typeof(bool), typeof(GameInventory));
        var shared = MemberBinding.Bind<Func<GameInventory, bool>>(AccessTools.Method("AutomationCore.AutomationStacking:IsSharedGrid"), typeof(bool), typeof(GameInventory));
        if (registered == null || shared == null || !SingleUnitFactory.IsAvailable)
        {
            registration.Fail("automation_stacking_signature_mismatch");
            return;
        }

        _createRules = () => new AutomationInventoryRules(registered, shared, SingleUnitFactory.Create);
    }
}
