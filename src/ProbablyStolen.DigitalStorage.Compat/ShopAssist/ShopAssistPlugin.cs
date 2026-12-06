using System;
using System.Collections.Generic;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Integration;

namespace ProbablyStolen.DigitalStorage.Compat.ShopAssist;

/// <summary>Supplies Shop Assist's placement runs from online digital stock.</summary>
[IntegrationPlugin]
public sealed class ShopAssistPlugin : IntegrationPlugin, IIntegrationVersionPolicy
{
    private IIntegrationOption<bool>? _auto;
    private IIntegrationOption<bool>? _stacks;
    private IIntegrationOption<bool>? _contents;

    /// <inheritdoc />
    public override string PluginUid => "digital_storage:shop_assist";

    /// <inheritdoc />
    public override string RequiredModId => ShopAssistTargets.ModId;

    /// <inheritdoc />
    public override IReadOnlyCollection<string> VerifiedVersions => Array.Empty<string>();

    /// <inheritdoc />
    public override string SettingSectionKey => "integration_shopassist_section";

    /// <inheritdoc />
    public override string SettingLabelKey => "integration_shopassist_label";

    /// <inheritdoc />
    public override string SettingTooltipKey => "integration_shopassist_tooltip";

    bool IIntegrationVersionPolicy.SupportsVersion(string version) => true;

    /// <inheritdoc />
    public override bool CanEnableByDefault() => true;

    /// <inheritdoc />
    public override void RegisterSettings(IIntegrationConfig config)
    {
        _auto = config.DefineBool("auto", true, "integration_shopassist_auto", "integration_shopassist_auto_desc");
        _stacks = config.DefineBool("stacks", true, "integration_shopassist_stacks", "integration_shopassist_stacks_desc");
        _contents = config.DefineBool("contents", false, "integration_shopassist_contents", "integration_shopassist_contents_desc");
    }

    /// <inheritdoc />
    public override void Register(IIntegrationRegistration registration)
    {
        registration.Log.Warning("shop_assist_version_unverified", "Shop Assist digital stocking awaits in-game verification.");
        ShopAssistTargets targets;
        try
        {
            targets = new ShopAssistTargets();
            if (!ShopAssistPatches.Matches(targets))
            {
                registration.Fail("the PlaceOne placement anchors changed");
                return;
            }
        }
        catch (Exception error)
        {
            registration.Fail($"the stocking bindings failed ({error.GetType().Name}): {error.Message}");
            return;
        }

        ShopAssistPatches.Configure(targets, registration.Log, ReadPolicy);
        registration.Patch(targets.PlaceOne, finalizer: AccessTools.Method(typeof(ShopAssistPatches), nameof(ShopAssistPatches.Finish)),
            transpiler: AccessTools.Method(typeof(ShopAssistPatches), nameof(ShopAssistPatches.Rewrite)));
        var invalidate = AccessTools.Method(typeof(ShopAssistPatches), nameof(ShopAssistPatches.Invalidate));
        registration.Patch(targets.Reset, prefix: invalidate);
        registration.Patch(targets.Cancel, prefix: invalidate);
        registration.Patch(targets.BeginManual, prefix: invalidate);
        registration.Verify(() => ShopAssistPatches.RewriteCount == ShopAssistPatches.ExpectedRewrites ? null : "the five PlaceOne rewrites were not applied");
    }

    /// <inheritdoc />
    public override void OnRuntimeAvailable(IDigitalStorageRuntime runtime) => ShopAssistPatches.Attach(runtime);

    /// <inheritdoc />
    public override void OnRuntimeUnavailable() => ShopAssistPatches.Attach(null);

    private ShopAssistPlacementPolicy ReadPolicy() => new(_auto?.Value ?? true, _stacks?.Value ?? true, _contents?.Value ?? false);
}
