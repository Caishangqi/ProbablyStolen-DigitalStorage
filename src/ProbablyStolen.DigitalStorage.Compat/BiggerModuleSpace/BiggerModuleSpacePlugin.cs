using System;
using System.Collections.Generic;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Api.Storage;

namespace ProbablyStolen.DigitalStorage.Compat.BiggerModuleSpace;

/// <summary>Keeps BiggerModuleSpace from resizing module bays of machines in frozen cells.</summary>
[IntegrationPlugin]
public sealed class BiggerModuleSpacePlugin : IntegrationPlugin
{
    private const string ModId = "sdjybn.biggermodulespace";

    /// <inheritdoc />
    public override string PluginUid => "digital_storage:bigger_module_space";
    /// <inheritdoc />
    public override string RequiredModId => ModId;
    /// <inheritdoc />
    public override IReadOnlyCollection<string> VerifiedVersions => Array.Empty<string>();
    /// <inheritdoc />
    public override string SettingSectionKey => "integration_bigger_module_space_section";
    /// <inheritdoc />
    public override string SettingLabelKey => "integration_bigger_module_space_label";
    /// <inheritdoc />
    public override string SettingTooltipKey => "integration_bigger_module_space_tooltip";

    /// <inheritdoc />
    public override bool CanEnableByDefault() => true;

    /// <inheritdoc />
    public override void RegisterContent(IContentRegistrationBatch batch)
    {
        // A settings change applies the new bay size to every machine it finds.
        DeferredRegister<StoredScanScope>.Create(batch.Registries, DigitalStorageRegistries.StoredScanScope, ModId)
            .Register("reapply_to_placed_machines", () => new StoredScanScope("BiggerModuleSpace.ConfigWindow.ReapplyToPlacedMachines",
                () => AccessTools.Method("BiggerModuleSpace.ConfigWindow:ReapplyToPlacedMachines", Type.EmptyTypes),
                StoredScanKind.Simulation));
    }
}
