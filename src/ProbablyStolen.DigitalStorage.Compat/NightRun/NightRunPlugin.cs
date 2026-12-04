using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Integration;

namespace ProbablyStolen.DigitalStorage.Compat.NightRun;

/// <summary>Integrates NightRun's item returns and ground-loss rules with digital storage.</summary>
[IntegrationPlugin]
public sealed class NightRunPlugin : IntegrationPlugin, IIntegrationVersionPolicy
{
    internal const string ModId = "nightrun";
    private const string TargetVersion = "0.1.8.1";
    private IIntegrationOption<bool>? _protect;
    private IIntegrationLog? _log;
    private Action<GameItem>? _forget;

    /// <inheritdoc />
    public override string PluginUid => "digital_storage:nightrun";

    /// <inheritdoc />
    public override string RequiredModId => ModId;

    /// <inheritdoc />
    public override IReadOnlyCollection<string> VerifiedVersions => Array.Empty<string>();

    /// <inheritdoc />
    public override string SettingSectionKey => "integration_nightrun_section";

    /// <inheritdoc />
    public override string SettingLabelKey => "integration_nightrun_label";

    /// <inheritdoc />
    public override string SettingTooltipKey => "integration_nightrun_tooltip";

    bool IIntegrationVersionPolicy.SupportsVersion(string version) => string.Equals(version, TargetVersion, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool CanEnableByDefault() => NightRunTargets.Resolve(Read, out _) != null;

    /// <inheritdoc />
    public override void RegisterSettings(IIntegrationConfig config) =>
        _protect = config.DefineBool("protect_stored_items_from_ground_loss", true,
            "integration_nightrun_protect_stored_items", "integration_nightrun_protect_stored_items_desc");

    /// <inheritdoc />
    public override void Register(IIntegrationRegistration registration)
    {
        if (!((IIntegrationVersionPolicy)this).SupportsVersion(registration.DetectedModVersion))
        {
            registration.Fail("unsupported_version");
            return;
        }
        var targets = NightRunTargets.Resolve(Read, out var failure);
        if (targets == null)
        {
            registration.Fail(failure);
            return;
        }
        var forget = (Action<GameItem>)targets.Forget.CreateDelegate(typeof(Action<GameItem>));
        var kind = targets.SendToStore.ReturnType;
        var fallback = targets.SendToStore.CreateDelegate(typeof(NightRunPatches.SendToStoreCall<>).MakeGenericType(kind));
        var noteName = targets.NoteName.CreateDelegate(typeof(NightRunPatches.NoteNameCall<>).MakeGenericType(kind));
        NightRunPatches.SendToStore = fallback;
        NightRunPatches.NoteName = noteName;
        NightRunPatches.Lost = Enum.ToObject(kind, NightRunTargets.LostReturnCode);
        _forget = forget;
        _log = registration.Log;

        registration.Patch(targets.InMain, postfix: AccessTools.Method(typeof(NightRunPatches), nameof(NightRunPatches.InMainPostfix)));
        registration.Patch(targets.Remember, postfix: AccessTools.Method(typeof(NightRunPatches), nameof(NightRunPatches.RememberPostfix)));
        registration.Patch(targets.Forget, postfix: AccessTools.Method(typeof(NightRunPatches), nameof(NightRunPatches.ForgetPostfix)));
        var clear = AccessTools.Method(typeof(NightRunPatches), nameof(NightRunPatches.ClearPostfix));
        registration.Patch(targets.EndTrip, postfix: clear);
        registration.Patch(targets.Clear, postfix: clear);
        registration.Patch(targets.TryOrigin, prefix: AccessTools.Method(typeof(NightRunPatches), nameof(NightRunPatches.TryOriginPrefix)),
            transpiler: AccessTools.Method(typeof(NightRunPatches), nameof(NightRunPatches.GuardOriginAccept)));
        registration.Patch(targets.TryPlaceAt, prefix: AccessTools.Method(typeof(NightRunPatches), nameof(NightRunPatches.TryPlaceAtPrefix)));
        registration.Patch(targets.Restore, transpiler: AccessTools.Method(typeof(NightRunPatches), nameof(NightRunPatches.GuardRestoreFallback)),
            finalizer: AccessTools.Method(typeof(NightRunPatches), nameof(NightRunPatches.RestoreFinalizer)));
        var guardFallback = AccessTools.Method(typeof(NightRunPatches), nameof(NightRunPatches.GuardMoveFallback));
        registration.Patch(targets.Sweep, transpiler: guardFallback);
        registration.Patch(targets.ReturnStrays, transpiler: guardFallback);
        registration.Patch(targets.InContainerGrid, prefix: AccessTools.Method(typeof(NightRunPatches), nameof(NightRunPatches.InContainerGridPrefix)));
    }

    /// <inheritdoc />
    public override void OnRuntimeAvailable(IDigitalStorageRuntime runtime)
    {
        if (_log == null || _forget == null) return;
        OnRuntimeUnavailable();
        NightRunPatches.Returns = new NightRunReturns(runtime, _log);
        NightRunPatches.ProtectFromGroundLoss = () => _protect?.Value ?? true;
        NightRunPatches.ForgetNativeOrigin = _forget;
    }

    /// <inheritdoc />
    public override void OnRuntimeUnavailable()
    {
        NightRunPatches.Returns?.Clear();
        NightRunPatches.Returns = null;
        NightRunPatches.ProtectFromGroundLoss = null;
        NightRunPatches.ForgetNativeOrigin = null;
    }

    private static IReadOnlyList<(OpCode Opcode, object? Operand)> Read(MethodBase method) =>
        PatchProcessor.ReadMethodBody(method).Select(code => (code.Key, (object?)code.Value)).ToArray();
}
