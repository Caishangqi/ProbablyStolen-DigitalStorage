using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Integration;

namespace ProbablyStolen.DigitalStorage.Compat.BiggerModuleSpace;

/// <summary>Keeps BiggerModuleSpace from resizing module bays of machines in frozen cells.</summary>
[IntegrationPlugin]
public sealed class BiggerModuleSpacePlugin : ScanScopePlugin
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
    protected override IReadOnlyList<(string Id, string Target, Func<MethodBase?> Resolve)> Scopes { get; } =
        new (string, string, Func<MethodBase?>)[]
        {
            ("reapply_to_placed_machines", "BiggerModuleSpace.ConfigWindow.ReapplyToPlacedMachines",
                () => AccessTools.Method("BiggerModuleSpace.ConfigWindow:ReapplyToPlacedMachines", Type.EmptyTypes))
        };
}
