using System;
using System.Collections.Generic;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Api.Storage;

namespace ProbablyStolen.DigitalStorage.Compat.BrewingExpansion;

/// <summary>Keeps Brewing Expansion's machine connections away from machines in frozen cells.</summary>
[IntegrationPlugin]
public sealed class BrewingExpansionPlugin : IntegrationPlugin
{
    private const string ModId = "brewing_expansion";

    /// <inheritdoc />
    public override string PluginUid => "digital_storage:brewing_expansion";
    /// <inheritdoc />
    public override string RequiredModId => ModId;
    /// <inheritdoc />
    public override IReadOnlyCollection<string> VerifiedVersions => Array.Empty<string>();
    /// <inheritdoc />
    public override string SettingSectionKey => "integration_brewing_expansion_section";
    /// <inheritdoc />
    public override string SettingLabelKey => "integration_brewing_expansion_label";
    /// <inheritdoc />
    public override string SettingTooltipKey => "integration_brewing_expansion_tooltip";

    /// <inheritdoc />
    public override bool CanEnableByDefault() => true;

    /// <inheritdoc />
    public override void RegisterContent(IContentRegistrationBatch batch)
    {
        var scopes = DeferredRegister<StoredScanScope>.Create(batch.Registries, DigitalStorageRegistries.StoredScanScope, ModId);
        // The transfer cable links machines in the daytime; every connection group reads its machines from this list.
        scopes.Register("transfer_cable_use", () => new StoredScanScope("BrewingExpansion.Formal.TransferCable.Use",
            () => AccessTools.Method("BrewingExpansion.Formal.TransferCable:Use", new[] { typeof(GameItem), typeof(GameItem) }),
            StoredScanKind.Simulation));
        scopes.Register("machine_connections_owned", () => new StoredScanScope("BrewingExpansion.Formal.MachineConnections.OwnedItems",
            () => AccessTools.Method("BrewingExpansion.Formal.MachineConnections:OwnedItems", Type.EmptyTypes),
            StoredScanKind.Simulation));
    }
}
