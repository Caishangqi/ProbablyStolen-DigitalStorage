using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Tests;

[TestFixture]
public sealed class StoredScanScopeInstallerTests
{
    private static readonly MethodInfo Target = typeof(StoredScanScopeInstallerTests).GetMethod(nameof(Scanned),
        BindingFlags.NonPublic | BindingFlags.Static)!;

    [Test]
    public void Install_PatchesEachFoundMethod_AndSkipsTheRest()
    {
        var applier = new RecordingApplier();
        var results = StoredScanScopeInstaller.Install(new[]
        {
            Entry("test:found", () => Target, StoredScanKind.Simulation),
            Entry("test:missing", () => null, StoredScanKind.Simulation),
            Entry("test:throws", () => throw new InvalidOperationException("lookup failed"), StoredScanKind.Simulation),
            Entry("test:abstract", () => typeof(System.IO.Stream).GetMethod(nameof(System.IO.Stream.Flush)), StoredScanKind.Presence)
        }, applier);

        Assert.That(results.Select(result => (result.Id, result.Found, result.Applied)), Is.EqualTo(new[]
        {
            ("test:found", true, true), ("test:missing", false, false), ("test:throws", false, false), ("test:abstract", false, false)
        }));
        Assert.That(applier.Applied, Is.EqualTo(new[] { Target }));
    }

    [Test]
    public void Install_ApplierThatRefuses_IsReportedForThatDeclarationOnly()
    {
        var applier = new RecordingApplier { Refuse = true };
        var results = StoredScanScopeInstaller.Install(new[]
        {
            Entry("test:refused", () => Target, StoredScanKind.Simulation),
            Entry("test:missing", () => null, StoredScanKind.Simulation)
        }, applier);

        Assert.That(results[0].Found, Is.True);
        Assert.That(results[0].Error, Is.InstanceOf<InvalidOperationException>());
        Assert.That(results[1].Found, Is.False);
    }

    [Test]
    public void Install_SecondDeclarationOnAMethod_IsRecordedWithoutAnotherPatch()
    {
        var applier = new RecordingApplier();
        var results = StoredScanScopeInstaller.Install(new[]
        {
            Entry("a:first", () => Target, StoredScanKind.Simulation),
            Entry("b:same", () => Target, StoredScanKind.Simulation),
            Entry("c:other", () => Target, StoredScanKind.Presence)
        }, applier);

        Assert.That(applier.Applied, Is.EqualTo(new[] { Target }));
        Assert.That(results.Select(result => (result.Id, result.Applied, result.DuplicateOf?.Id, result.Conflicts)), Is.EqualTo(new[]
        {
            ("a:first", true, (string?)null, false), ("b:same", false, "a:first", false), ("c:other", false, "a:first", true)
        }));
    }

    [Test]
    public void Install_DeclarationAfterARefusedOne_GetsItsOwnTry()
    {
        var applier = new RecordingApplier { RefuseFirst = true };
        var results = StoredScanScopeInstaller.Install(new[]
        {
            Entry("a:refused", () => Target, StoredScanKind.Simulation),
            Entry("b:next", () => Target, StoredScanKind.Simulation)
        }, applier);

        Assert.That(results.Select(result => (result.Applied, result.DuplicateOf)), Is.EqualTo(new[]
        {
            (false, (StoredScanScopeResult?)null), (true, (StoredScanScopeResult?)null)
        }));
        Assert.That(applier.Applied, Is.EqualTo(new[] { Target }));
    }

    [Test]
    public void Remove_TakesOffOnlyTheAppliedScopes()
    {
        var applier = new RecordingApplier();
        var results = StoredScanScopeInstaller.Install(new[]
        {
            Entry("test:found", () => Target, StoredScanKind.Simulation),
            Entry("test:missing", () => null, StoredScanKind.Simulation)
        }, applier);

        StoredScanScopeInstaller.Remove(results, applier);

        Assert.That(applier.Removed, Is.EqualTo(new[] { Target }));
    }

    [TestCase(StoredScanKind.Simulation)]
    [TestCase(StoredScanKind.Presence)]
    public void Patch_StartsTheDeclaredScope_AndItsFinalizerEndsIt(StoredScanKind kind)
    {
        var patch = StoredScanScopeInstaller.Patch(new StoredScanScope("test", () => Target, kind));
        var other = kind == StoredScanKind.Simulation ? StoredScanKind.Presence : StoredScanKind.Simulation;
        var error = new InvalidOperationException("method failed");

        using (StoredScan.Enter(other))
        {
            var prefixArgs = new object?[] { null };
            patch.Prefix!.Invoke(null, prefixArgs);
            Assert.That(StoredScan.Current, Is.EqualTo(kind));

            var rethrown = patch.Finalizer!.Invoke(null, new[] { prefixArgs[0], error });

            Assert.That(rethrown, Is.SameAs(error));
            Assert.That(StoredScan.Current, Is.EqualTo(other));
        }
    }

    [Test]
    public void BuiltinDeclarations_RegisterUnderDigitalStorage()
    {
        using var service = new DigitalStorageContentService();
        service.RegisterBatch("digital_storage", batch => BuiltinStoredItemCycle.Register(batch.Registries));

        service.Bootstrap(false);

        var scopes = service.GetRegistry<StoredScanScope>(DigitalStorageRegistries.StoredScanScope.EntryId).Entries;
        Assert.That(scopes.Select(entry => entry.Key.ToString()),
            Is.EquivalentTo(BuiltinStoredItemCycle.NativeScopes.Select(scope => "digital_storage:" + scope.Id)));
        Assert.That(scopes.Count(entry => entry.Value.Kind == StoredScanKind.Presence), Is.EqualTo(1));
        var actions = service.GetRegistry<StoredCycleAction>(DigitalStorageRegistries.StoredCycleAction.EntryId).Entries;
        Assert.That(actions.Select(entry => entry.Key.ToString()), Is.EqualTo(new[] { "digital_storage:stolen_heat" }));
        Assert.That(actions.Single().Value.Phase, Is.EqualTo(StoredCyclePhase.Main));
    }

    [Test]
    public void Bootstrap_DropsScanScopesRegisteredForAnotherNamespace()
    {
        using var service = new DigitalStorageContentService();
        service.RegisterBatch("good_mod", batch => DeferredRegister<StoredScanScope>
            .Create(batch.Registries, DigitalStorageRegistries.StoredScanScope, "good_mod")
            .Register("scan", () => new StoredScanScope("Good.Scan", () => Target, StoredScanKind.Simulation)));
        service.RegisterBatch("bad_mod", batch => DeferredRegister<StoredScanScope>
            .Create(batch.Registries, DigitalStorageRegistries.StoredScanScope, "good_mod")
            .Register("other", () => new StoredScanScope("Bad.Scan", () => Target, StoredScanKind.Simulation)));

        service.Bootstrap(false);

        Assert.That(service.GetRegistry<StoredScanScope>(DigitalStorageRegistries.StoredScanScope.EntryId).Entries
            .Select(entry => entry.Key.ToString()), Is.EqualTo(new[] { "good_mod:scan" }));
    }

    private static void Scanned()
    {
    }

    private static KeyValuePair<string, StoredScanScope> Entry(string id, Func<MethodBase?> resolve, StoredScanKind kind) =>
        new(id, new StoredScanScope(id, resolve, kind));

    private sealed class RecordingApplier : IGamePatchApplier
    {
        internal List<MethodBase> Applied { get; } = new();
        internal List<MethodBase> Removed { get; } = new();
        internal bool Refuse { get; set; }
        internal bool RefuseFirst { get; set; }

        public void Apply(MethodBase target, GamePatch patch)
        {
            if (Refuse || RefuseFirst)
            {
                RefuseFirst = false;
                throw new InvalidOperationException("refused");
            }

            Applied.Add(target);
        }

        public void Remove(MethodBase target, GamePatch patch) => Removed.Add(target);
    }
}
