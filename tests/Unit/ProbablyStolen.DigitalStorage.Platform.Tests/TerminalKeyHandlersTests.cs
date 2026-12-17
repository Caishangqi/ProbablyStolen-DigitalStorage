using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Keys;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Tests;

[TestFixture]
internal sealed class TerminalKeyHandlersTests
{
    private readonly List<string> _diagnostics = new();

    [SetUp]
    public void SetUp() => _diagnostics.Clear();

    [Test]
    public void Find_GivesTheHandlerOfTheKeyType()
    {
        var fluids = new StubHandler(KeyType.Fluids());
        var handlers = Create(_ => fluids);
        Assert.That(handlers.Find(new FluidBucketKey(1, 0)), Is.SameAs(fluids));
        Assert.That(handlers.Find(new ItemKey("item.apple")), Is.Null);
    }

    [Test]
    public void Create_GivesEachFactoryTheHost()
    {
        ITerminalKeyHost? seen = null;
        var host = new StubHost();
        _ = new TerminalKeyHandlers(new TerminalKeyHandlerFactory[]
        {
            given =>
            {
                seen = given;
                return new StubHandler(KeyType.Fluids());
            },
        }, host, _diagnostics.Add);
        Assert.That(seen, Is.SameAs(host));
    }

    [Test]
    public void Create_RefusesASecondHandlerForTheSameType()
    {
        var first = new StubContainerHandler(KeyType.Fluids());
        var handlers = Create(_ => first, _ => new StubContainerHandler(KeyType.Fluids()));
        Assert.That(handlers.Find(new FluidBucketKey(1, 0)), Is.SameAs(first));
        Assert.That(handlers.Containers, Is.EqualTo(new[] { first }));
        Assert.That(_diagnostics, Is.EqualTo(new[] { "terminal_key_handlers refused=handler type=fluids reason=duplicate" }));
    }

    [Test]
    public void Containers_ListOnlyHandlersOfContainers()
    {
        var plain = new StubHandler(KeyType.Items());
        var containers = new StubContainerHandler(KeyType.Fluids());
        var handlers = Create(_ => plain, _ => containers);
        Assert.That(handlers.Containers, Is.EqualTo(new ITerminalContainerHandler[] { containers }));
    }

    [Test]
    public void Create_RefusesAFactoryThatReturnsNothing() =>
        Assert.Throws<InvalidOperationException>(new Action(() => Create(_ => null!)));

    private TerminalKeyHandlers Create(params TerminalKeyHandlerFactory[] factories) =>
        new(factories, new StubHost(), _diagnostics.Add);

    private class StubHandler : ITerminalKeyHandler
    {
        internal StubHandler(KeyType type) => KeyType = type;

        public KeyType KeyType { get; }

        public bool OwnsGesture => false;

        public RichText? Tooltip(TerminalEntry entry) => null;

        public bool TryPress(PointerGesture gesture, DisplayEntry group, float? nativeThreshold) => false;

        public bool HandleGesture(PointerGesture gesture) => false;

        public void EndGesture()
        {
        }
    }

    private sealed class StubContainerHandler : StubHandler, ITerminalContainerHandler
    {
        internal StubContainerHandler(KeyType type) : base(type)
        {
        }

        public bool Hover(IReadOnlyList<GameItem> items, bool group) => false;

        public void Leave()
        {
        }

        public void Wheel(float steps)
        {
        }

        public void Pour(IReadOnlyList<GameItem> items, bool group)
        {
        }

        public bool TryRelease(GameItem item) => false;

        public ContainerDragHint? Hint() => null;
    }

    private sealed class StubHost : ITerminalKeyHost
    {
        public ModText Text => null!;

        public StorageMenu Menu => null!;

        public Camera? EventCamera => null;

        public DragGhostView? Ghost => null;

        public DragAmountBadgeView? AmountBadge => null;

        public bool AcceptsInput() => true;

        public bool AcceptsCommit() => true;

        public DisplayEntry? GroupAt(Vector3 pointer, out int slotIndex)
        {
            slotIndex = -1;
            return null;
        }

        public void StrokeSlot(int slotIndex)
        {
        }

        public void HideGridTooltips()
        {
        }

        public ItemPicture? Picture(Key key) => null;

        public void ShowCandidateTargets(Func<GameItemElement, bool> accepts) { }

        public void HoverCandidateTarget(GameItemElement? item, bool? accepted) { }

        public void HideCandidateTargets() { }

        public void ShowResult(string textKey, params object[] args)
        {
        }
    }
}
