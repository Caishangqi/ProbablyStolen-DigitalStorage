using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Compat.ClientDemandHighlight;

namespace ProbablyStolen.DigitalStorage.GameBindingTests;

[TestFixture]
internal sealed class ClientDemandHighlightBindingTests
{
    [TestCase("1.3.8", true)]
    [TestCase("1.3.9", false)]
    [TestCase("1.3.14", true)]
    [TestCase("1.4.0", true)]
    [TestCase("2.0.0", true)]
    [TestCase("1.3.14-preview", true)]
    [TestCase("", true)]
    public void TerminalHighlight_RegistersWithAnAdvisoryForUnverifiedVersions(string version, bool warn)
    {
        var plugin = new ClientDemandHighlightPlugin();
        var policy = typeof(IntegrationPlugin).Assembly.GetType(
            "ProbablyStolen.DigitalStorage.Api.Integration.IIntegrationVersionPolicy", throwOnError: true)!;
        var registration = new LookupOnlyRegistration(version);

        Assert.That(policy.IsInstanceOfType(plugin), Is.True);
        Assert.That(policy.GetMethod("SupportsVersion")!.Invoke(plugin, new object[] { version }), Is.True);
        plugin.Register(registration);

        Assert.That(registration.Warnings, Is.EqualTo(warn ? new[] { "client_demand_version_unverified" } : Array.Empty<string>()));
        Assert.That(registration.Failures, Is.Empty);
        Assert.That(registration.Targets, Has.Count.EqualTo(18));
        Assert.That(registration.Targets.Distinct().Count(), Is.EqualTo(18));
        Assert.That(registration.Decorations, Is.EqualTo(new[] { ("demand", "client_demand_border") }));
    }

    [Test]
    public void NativeLookup_RequiresAnExactParameterType()
    {
        var loose = typeof(AssignableSignature).GetMethod(nameof(AssignableSignature.SellItem))!;
        var exact = typeof(ExactSignature).GetMethod(nameof(ExactSignature.SellItem))!;
        var patches = typeof(ClientDemandHighlightPlugin).Assembly.GetType(
            "ProbablyStolen.DigitalStorage.Compat.ClientDemandHighlight.ClientDemandPatches", throwOnError: true)!;
        var find = patches.GetMethod("FindTarget", BindingFlags.Static | BindingFlags.NonPublic)!;

        MethodInfo? Find(params MethodInfo[] methods) => (MethodInfo?)find.Invoke(null,
            new object[] { methods, nameof(ExactSignature.SellItem), typeof(void), new[] { typeof(GameItem) } });

        Assert.That(Find(loose), Is.Null);
        Assert.That(Find(loose, exact), Is.EqualTo(exact));
    }

    private sealed class AssignableSignature
    {
        public void SellItem(object item) { }
    }

    private sealed class ExactSignature
    {
        public void SellItem(GameItem item) { }
    }

    private sealed class LookupOnlyRegistration : ITerminalDecorationRegistration, IIntegrationLog
    {
        internal LookupOnlyRegistration(string detectedModVersion) => DetectedModVersion = detectedModVersion;

        internal List<string> Failures { get; } = new();
        internal List<string> Warnings { get; } = new();
        internal List<MethodBase> Targets { get; } = new();
        internal List<(string Id, string OverlayKey)> Decorations { get; } = new();

        public string DetectedModVersion { get; }
        public IDigitalStorageRuntime Runtime => throw new NotSupportedException();
        public IIntegrationLog Log => this;
        public Action InvalidateSlotDecorations => throw new NotSupportedException();

        public void Warning(string eventName, string text) => Warnings.Add(eventName);

        public void Info(string eventName, string text) => throw new NotSupportedException();

        public void AddSlotDecoration(string id, string overlayKey, Func<IReadOnlyList<GameItem>, IReadOnlyList<int?>> evaluate) =>
            Decorations.Add((id, overlayKey));

        public void Patch(MethodBase? target, MethodInfo? prefix = null, MethodInfo? postfix = null,
            MethodInfo? transpiler = null, MethodInfo? finalizer = null)
        {
            if (target == null || postfix == null || !postfix.IsStatic)
            {
                Fail("The patch target or postfix did not resolve.");
                return;
            }

            foreach (var parameter in postfix.GetParameters())
                if (parameter.Name != "__instance" || target.DeclaringType == null ||
                    !parameter.ParameterType.IsAssignableFrom(target.DeclaringType))
                    Fail($"Cannot bind {postfix.Name} to {target}.");

            Targets.Add(target);
        }

        public void Fail(string reason) => Failures.Add(reason);

        public void Verify(Func<string?> check) => throw new NotSupportedException();
    }
}
