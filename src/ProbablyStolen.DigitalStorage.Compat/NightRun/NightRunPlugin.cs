using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Integration;

namespace ProbablyStolen.DigitalStorage.Compat.NightRun;

/// <summary>Integrates NightRun's item returns and ground-loss rules with digital storage.</summary>
[IntegrationPlugin]
public sealed class NightRunPlugin : IntegrationPlugin
{
    internal const string ModId = "nightrun";
    private IIntegrationOption<bool>? _protect;
    private IIntegrationLog? _log;
    private Action<GameItem>? _forget;
    private Action<GameItem>? _remember;
    private Func<bool>? _shelfIsOpen;

    /// <inheritdoc />
    public override string PluginUid => "digital_storage:nightrun";

    /// <inheritdoc />
    public override string RequiredModId => ModId;

    /// <inheritdoc />
    public override IReadOnlyCollection<string> VerifiedVersions { get; } = Array.AsReadOnly(new[] { "0.3.10.2" });

    /// <inheritdoc />
    public override string SettingSectionKey => "integration_nightrun_section";

    /// <inheritdoc />
    public override string SettingLabelKey => "integration_nightrun_label";

    /// <inheritdoc />
    public override string SettingTooltipKey => "integration_nightrun_tooltip";

    /// <inheritdoc />
    public override void RegisterSettings(IIntegrationConfig config) =>
        _protect = config.DefineBool("protect_stored_items_from_ground_loss", true,
            "integration_nightrun_protect_stored_items", "integration_nightrun_protect_stored_items_desc");

    /// <inheritdoc />
    public override void Register(IIntegrationRegistration registration)
    {
        var targets = NightRunTargets.Resolve(Read, out var failure);
        if (targets == null)
        {
            registration.Fail(failure);
            return;
        }
        _forget = (Action<GameItem>)targets.Forget.CreateDelegate(typeof(Action<GameItem>));
        _remember = (Action<GameItem>)targets.Remember.CreateDelegate(typeof(Action<GameItem>));
        _shelfIsOpen = (Func<bool>)targets.ShelfIsOpen.CreateDelegate(typeof(Func<bool>));
        _log = registration.Log;

        registration.Patch(targets.InMain, postfix: Patch(nameof(NightRunPatches.InMainPostfix)));
        registration.Patch(targets.Remember, postfix: Patch(nameof(NightRunPatches.RememberPostfix)));
        registration.Patch(targets.Forget, postfix: Patch(nameof(NightRunPatches.ForgetPostfix)));
        registration.Patch(targets.EndTrip, postfix: Patch(nameof(NightRunPatches.ClearPostfix)));
        registration.Patch(targets.Clear, postfix: Patch(nameof(NightRunPatches.ClearPostfix)));
        registration.Patch(targets.TryOrigin, prefix: Patch(nameof(NightRunPatches.TryOriginPrefix)));
        registration.Patch(targets.NativeOrigin, transpiler: Patch(nameof(NightRunPatches.GuardOriginAccept)));
        registration.Patch(targets.TryPlaceAt, prefix: Patch(nameof(NightRunPatches.TryPlaceAtPrefix)));
        registration.Patch(targets.Send, prefix: Patch(nameof(NightRunPatches.SendPrefix)));
        registration.Patch(targets.TrySpot, prefix: Patch(nameof(NightRunPatches.TrySpotPrefix)));
        registration.Patch(targets.Note, prefix: Patch(nameof(NightRunPatches.NotePrefix)));
        registration.Patch(targets.Restore, transpiler: Patch(nameof(NightRunPatches.GuardRestoreFallback)));
        registration.Patch(targets.InContainerGrid, prefix: Patch(nameof(NightRunPatches.InContainerGridPrefix)));
    }

    /// <inheritdoc />
    public override void OnRuntimeAvailable(IDigitalStorageRuntime runtime)
    {
        if (_log == null || _forget == null) return;
        OnRuntimeUnavailable();
        NightRunPatches.Returns = new NightRunReturns(runtime, _log);
        NightRunPatches.ProtectFromGroundLoss = () => _protect?.Value ?? true;
        NightRunPatches.ForgetNativeOrigin = _forget;
        NightRunPatches.RememberNativeOrigin = _remember;
        NightRunPatches.ShelfIsOpen = _shelfIsOpen;
    }

    /// <inheritdoc />
    public override void OnRuntimeUnavailable()
    {
        NightRunPatches.Returns?.Clear();
        NightRunPatches.Returns = null;
        NightRunPatches.ProtectFromGroundLoss = null;
        NightRunPatches.ForgetNativeOrigin = null;
        NightRunPatches.RememberNativeOrigin = null;
        NightRunPatches.ShelfIsOpen = null;
        NightRunPatches.SendPrefix();
    }

    private static MethodInfo Patch(string name) => AccessTools.Method(typeof(NightRunPatches), name);

    private static IReadOnlyList<CodeInstruction> Read(MethodBase method) => PatchProcessor.GetOriginalInstructions(method);
}
