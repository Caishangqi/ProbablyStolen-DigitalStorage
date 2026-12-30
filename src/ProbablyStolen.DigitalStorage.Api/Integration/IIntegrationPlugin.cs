using System;
using System.Collections.Generic;
using System.Reflection;

namespace ProbablyStolen.DigitalStorage.Api.Integration;

/// <summary>
/// Marks an <see cref="IIntegrationPlugin"/> for discovery. The class needs a public parameterless constructor.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class IntegrationPluginAttribute : Attribute
{
}

/// <summary>
/// The integration host only calls a plugin when the mod it names is enabled, and calls its phases in order:
/// <see cref="Register"/> once all mods are enabled, then
/// <see cref="OnRuntimeAvailable"/> for each loaded game and <see cref="OnRuntimeUnavailable"/> before the next one or
/// when Digital Storage stops. An exception in a phase disables only this plugin.
/// </summary>
public interface IIntegrationPlugin
{
    /// <summary>Gets the unique plugin id, for example <c>digital_storage:other_mod</c>.</summary>
    string PluginUid { get; }

    /// <summary>Gets the id of the mod this plugin works with.</summary>
    string RequiredModId { get; }

    /// <summary>
    /// Gets the versions of that mod the plugin was tested with. Any other version only gets a warning; it neither
    /// turns the plugin off nor changes its default.
    /// </summary>
    IReadOnlyCollection<string> VerifiedVersions { get; }

    /// <summary>
    /// Gets the Digital Storage localization key of the plugin's settings header, usually the other mod's name. Each
    /// plugin has its own header; it must differ from every other header.
    /// </summary>
    string SettingSectionKey { get; }

    /// <summary>Gets the Digital Storage localization key of the plugin's settings switch label.</summary>
    string SettingLabelKey { get; }

    /// <summary>Gets the Digital Storage localization key of the plugin's settings switch tooltip.</summary>
    string SettingTooltipKey { get; }

    /// <summary>
    /// Defines the plugin's own options below its switch. Called once, when the other mod is enabled and loaded,
    /// whether or not the switch is on, so players can set options before turning the plugin on.
    /// </summary>
    void RegisterSettings(IIntegrationConfig config);

    /// <summary>
    /// Contributes content that describes the other mod's items, such as
    /// <c>DigitalStorageRegistries.VolatileItemFeature</c> entries. Called once, before the registries
    /// freeze and before <see cref="Register"/>, when the other mod is installed and running,
    /// whether or not the switch is on: content stays the same for the whole session. The batch is owned by
    /// <see cref="RequiredModId"/>, so entries that must be in their owner's namespace use that id.
    /// </summary>
    void RegisterContent(IContentRegistrationBatch batch);

    /// <summary>
    /// Called before <see cref="Register"/> when the detected version is not in <see cref="VerifiedVersions"/>.
    /// </summary>
    void OnUnverifiedVersion(IIntegrationRegistration registration);

    /// <summary>
    /// Finds the members of the other mod the plugin needs and requests patches. Plugins are on by default for every
    /// version, so this check alone decides compatibility: call <see cref="IIntegrationRegistration.Fail"/> when a
    /// needed member is missing or changed. The host applies patches only if all targets resolve.
    /// </summary>
    void Register(IIntegrationRegistration registration);

    /// <summary>Called when a game is loaded and the plugin is registered.</summary>
    void OnRuntimeAvailable(IDigitalStorageRuntime runtime);

    /// <summary>Called before the next game loads, when the switch turns off, or when Digital Storage stops.</summary>
    void OnRuntimeUnavailable();
}

/// <summary>Base class with empty phase callbacks. Plugins override the phases they need.</summary>
public abstract class IntegrationPlugin : IIntegrationPlugin
{
    /// <inheritdoc />
    public abstract string PluginUid { get; }

    /// <inheritdoc />
    public abstract string RequiredModId { get; }

    /// <inheritdoc />
    public abstract IReadOnlyCollection<string> VerifiedVersions { get; }

    /// <inheritdoc />
    public abstract string SettingSectionKey { get; }

    /// <inheritdoc />
    public abstract string SettingLabelKey { get; }

    /// <inheritdoc />
    public abstract string SettingTooltipKey { get; }

    /// <inheritdoc />
    public virtual void RegisterSettings(IIntegrationConfig config)
    {
    }

    /// <inheritdoc />
    public virtual void RegisterContent(IContentRegistrationBatch batch)
    {
    }

    /// <summary>Writes a warning with the detected and the tested versions; override to add plugin-specific advice.</summary>
    public virtual void OnUnverifiedVersion(IIntegrationRegistration registration)
    {
        if (registration == null) throw new ArgumentNullException(nameof(registration));
        registration.Log.Warning("integration_version_unverified",
            $"{RequiredModId} version '{registration.DetectedModVersion}' has not been tested (tested: {string.Join(", ", VerifiedVersions)}). Its members are checked before the integration starts.");
    }

    /// <inheritdoc />
    public virtual void Register(IIntegrationRegistration registration)
    {
    }

    /// <inheritdoc />
    public virtual void OnRuntimeAvailable(IDigitalStorageRuntime runtime)
    {
    }

    /// <inheritdoc />
    public virtual void OnRuntimeUnavailable()
    {
    }
}

/// <summary>What a plugin can request in its register phase.</summary>
public interface IIntegrationRegistration
{
    /// <summary>Gets the version of the required mod from its manifest.</summary>
    string DetectedModVersion { get; }

    /// <summary>Gets the runtime; plugins may keep it for their patches.</summary>
    IDigitalStorageRuntime Runtime { get; }

    /// <summary>Gets the compatibility log for this plugin; plugins may keep it for their patches.</summary>
    IIntegrationLog Log { get; }

    /// <summary>
    /// Requests a Harmony patch. <paramref name="target"/> is null when the plugin could not find the method; the host
    /// then marks the plugin incompatible and applies none of its patches. Patch methods must be static methods of the
    /// plugin's own types.
    /// </summary>
    void Patch(MethodBase? target, MethodInfo? prefix = null, MethodInfo? postfix = null,
        MethodInfo? transpiler = null, MethodInfo? finalizer = null);

    /// <summary>
    /// Marks the plugin incompatible, for checks other than a missing target; the host applies none of its patches.
    /// The first reason wins and is logged if it is a lowercase snake_case code of at most 64 characters.
    /// </summary>
    void Fail(string reason);

    /// <summary>
    /// Adds a check the host runs after it applied the plugin's patches, for example whether a transpiler found the
    /// call it rewrites. A check that returns a reason marks the plugin incompatible and removes its patches.
    /// </summary>
    void Verify(Func<string?> check);
}

/// <summary>Registers batch slot decorations owned by one integration plugin.</summary>
public interface ITerminalDecorationRegistration : IIntegrationRegistration
{
    /// <summary>
    /// Gets the main-thread invalidation callback for the current runtime. Obtain it in
    /// <see cref="IIntegrationPlugin.OnRuntimeAvailable"/> for each game. Earlier callbacks become permanent no-ops
    /// when that runtime or registration ends.
    /// </summary>
    Action InvalidateSlotDecorations { get; }

    /// <summary>
    /// Registers a stable decoration identifier and a local texture key from Digital Storage's loaded assets during
    /// the plugin's register phase. An unavailable texture rejects the plugin's registration.
    /// The evaluator runs synchronously on the main thread. It receives borrowed samples in visible slot order and
    /// must not modify or retain them. Return one value per sample: null for no overlay or a 24-bit 0xRRGGBB tint.
    /// </summary>
    void AddSlotDecoration(string id, string overlayKey,
        Func<IReadOnlyList<GameItem>, IReadOnlyList<int?>> evaluate);
}
