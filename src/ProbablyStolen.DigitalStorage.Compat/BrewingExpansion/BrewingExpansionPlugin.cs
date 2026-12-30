using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Integration;

namespace ProbablyStolen.DigitalStorage.Compat.BrewingExpansion;

/// <summary>Keeps Brewing Expansion's machine connections away from machines in frozen cells.</summary>
[IntegrationPlugin]
public sealed class BrewingExpansionPlugin : ScanScopePlugin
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
    protected override IReadOnlyList<(string Id, string Target, Func<MethodBase?> Resolve)> Scopes { get; } =
        new (string, string, Func<MethodBase?>)[]
        {
            // Every connection group reads its machines from OwnedItems.
            ("transfer_cable_use", "BrewingExpansion.Formal.TransferCable.Use",
                () => AccessTools.Method("BrewingExpansion.Formal.TransferCable:Use", new[] { typeof(GameItem), typeof(GameItem) })),
            ("machine_connections_owned", "BrewingExpansion.Formal.MachineConnections.OwnedItems",
                () => AccessTools.Method("BrewingExpansion.Formal.MachineConnections:OwnedItems", Type.EmptyTypes))
        };
}
