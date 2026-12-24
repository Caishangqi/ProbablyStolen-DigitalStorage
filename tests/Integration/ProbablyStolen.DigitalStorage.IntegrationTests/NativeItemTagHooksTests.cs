using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Platform.Events;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class NativeItemTagHooksTests
{
    [Test]
    public void EnumLookup_OnlyReportsTheMatchingStateOnItsFirstValidation()
    {
        using var events = new StorageEventBus(error => Assert.Fail(error));
        using var hooks = NativeItemTagHooks.Attach(events, () => false);
        var seen = new List<GameItem>();
        using var subscription = events.Subscribe<ItemTagsChanged>(change => seen.Add(change.Item));
        var item = new GameItem("item");
        var other = new GameItem("other");

        NativeItemTagHooks.ShapeStateValidated(item);
        NativeItemTagHooks.EnumTagTouched(item.state);
        NativeItemTagHooks.ShapeStateValidated(other);
        Assert.That(seen, Is.Empty);

        NativeItemTagHooks.ShapeStateValidated(item);
        NativeItemTagHooks.ShapeStateValidated(item);
        Assert.That(seen, Is.EqualTo(new[] { item }));
    }

    [Test]
    public void PausedResetAndDisposedHooks_DoNotDeliverTagSignals()
    {
        using var events = new StorageEventBus(error => Assert.Fail(error));
        var paused = false;
        using var hooks = NativeItemTagHooks.Attach(events, () => paused);
        var seen = new List<GameItem>();
        using var subscription = events.Subscribe<ItemTagsChanged>(change => seen.Add(change.Item));
        var item = new GameItem("item");

        NativeItemTagHooks.EnumTagTouched(item.state);
        paused = true;
        NativeItemTagHooks.TagWritten(item);
        NativeItemTagHooks.ShapeStateValidated(item);
        NativeItemTagHooks.EnumTagTouched(item.state);
        paused = false;
        NativeItemTagHooks.ShapeStateValidated(item);

        NativeItemTagHooks.EnumTagTouched(item.state);
        hooks.Reset();
        NativeItemTagHooks.ShapeStateValidated(item);
        hooks.Dispose();
        NativeItemTagHooks.TagWritten(item);
        Assert.That(seen, Is.Empty);
    }

    [Test]
    public void LiquidTags_AreReportedOnlyWhenTheirNumberChanged()
    {
        using var events = new StorageEventBus(error => Assert.Fail(error));
        var paused = false;
        using var hooks = NativeItemTagHooks.Attach(events, () => paused);
        var seen = new List<GameItem>();
        using var subscription = events.Subscribe<FluidContentsChanged>(change => seen.Add(change.Item));
        var bottle = new GameItem("bottle");

        Write("CURRENT_PART_WATER", 500);
        Assert.That(seen, Is.EqualTo(new[] { bottle }), "a liquid poured into an empty container");
        Write("CURRENT_PART_WATER", 500);
        Write("CONTAINER_TEMP_TAG", 80);
        Assert.That(seen, Has.Count.EqualTo(1), "an unchanged amount or a temperature is not a liquid change");
        Write("LIQUID_CONTAINER_CAPACITY", 900);
        Assert.That(seen, Has.Count.EqualTo(2));

        paused = true;
        Write("CURRENT_PART_WATER", 100);
        Assert.That(seen, Has.Count.EqualTo(2));
        Assert.That(bottle.state.dict.ContainsKey("CURRENT_PART_ALCOHOL"), Is.False, "reading never creates a tag");

        void Write(string tag, int value)
        {
            var before = NativeItemTagHooks.FluidBefore(bottle, tag);
            bottle.ModifyTag(tag, state => state.SetInt(value).Enable());
            NativeItemTagHooks.FluidAfter(bottle, tag, before);
        }
    }
}
