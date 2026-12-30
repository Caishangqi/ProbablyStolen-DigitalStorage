using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Api.Storage;

namespace ProbablyStolen.DigitalStorage.Compat;

/// <summary>
/// A plugin that only keeps methods of the other mod away from items in frozen cells. Each scope works alone and the
/// host logs those without a method, so the plugin is incompatible only when none of its methods exists.
/// </summary>
public abstract class ScanScopePlugin : IntegrationPlugin
{
    /// <summary>Gets the entry id, the method name for logs and the lookup of every scope.</summary>
    protected abstract IReadOnlyList<(string Id, string Target, Func<MethodBase?> Resolve)> Scopes { get; }

    /// <inheritdoc />
    public sealed override void RegisterContent(IContentRegistrationBatch batch)
    {
        var scopes = DeferredRegister<StoredScanScope>.Create(batch.Registries, DigitalStorageRegistries.StoredScanScope, RequiredModId);
        foreach (var (id, target, resolve) in Scopes)
            scopes.Register(id, () => new StoredScanScope(target, resolve, StoredScanKind.Simulation));
    }

    /// <inheritdoc />
    public sealed override void Register(IIntegrationRegistration registration)
    {
        if (!Scopes.Any(scope => Exists(scope.Resolve))) registration.Fail("scan_methods_missing");
    }

    private static bool Exists(Func<MethodBase?> resolve)
    {
        try
        {
            return resolve() != null;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
