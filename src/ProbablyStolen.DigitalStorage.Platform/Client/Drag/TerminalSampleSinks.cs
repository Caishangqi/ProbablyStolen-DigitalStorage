using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Drag;

/// <summary>
/// A mod page that takes samples dragged out of a terminal. A sample only describes what was dragged; nothing is
/// extracted from storage, so dropping on a sink never moves items or liquid.
/// </summary>
internal interface ISampleSink
{
    /// <summary>Gets whether the sink takes samples at a screen point right now.</summary>
    bool Accepts(PointerPoint point);

    /// <summary>Removes the landing preview.</summary>
    void ClearHover();
}

/// <summary>A mod page that takes item samples dragged out of a terminal.</summary>
internal interface ITerminalSampleSink : ISampleSink
{
    /// <summary>Shows where the dragged samples would land.</summary>
    void Hover(PointerPoint point, IReadOnlyList<ItemKey> samples);

    /// <summary>Captures the destination and payload before cancellation clears the drag.</summary>
    Action? PrepareCommit(PointerPoint point, IReadOnlyList<TerminalRuleSample> samples, ItemPicture? representative);
}

/// <summary>A mod page that takes a bucket card dragged out of a terminal as a sample of the liquid it holds.</summary>
internal interface ITerminalFluidSampleSink : ISampleSink
{
    /// <summary>Shows where the sample would land.</summary>
    void Hover(PointerPoint point);

    /// <summary>Captures the destination and the bucket's contents before the drag ends.</summary>
    Action? PrepareCommit(PointerPoint point, FluidMixture sample);
}

internal readonly struct TerminalRuleSample
{
    internal TerminalRuleSample(ItemKey key, ItemPicture? picture, GameItem? item) => (Key, Picture, Item) = (key, picture, item);

    internal ItemKey Key { get; }
    internal ItemPicture? Picture { get; }

    /// <summary>Gets an instance of the item to read its state from, such as a container's liquid, or null; never moved.</summary>
    internal GameItem? Item { get; }
}

/// <summary>The open sample sinks; the terminal asks them before it looks for a native drop target.</summary>
internal static class TerminalSampleSinks
{
    private static readonly List<ISampleSink> Sinks = new();

    /// <summary>Registers a sink until the returned handle is disposed.</summary>
    internal static IDisposable Register(ISampleSink sink)
    {
        if (sink == null) throw new ArgumentNullException(nameof(sink));
        Sinks.Add(sink);
        return new Registration(sink);
    }

    /// <summary>Finds the sink of a kind that takes samples at a point, the most recently opened first.</summary>
    internal static TSink? Find<TSink>(PointerPoint point) where TSink : class, ISampleSink
    {
        for (var index = Sinks.Count - 1; index >= 0; index--)
            if (Sinks[index] is TSink sink && sink.Accepts(point)) return sink;
        return null;
    }

    private sealed class Registration : IDisposable
    {
        private ISampleSink? _sink;
        internal Registration(ISampleSink sink) => _sink = sink;

        public void Dispose()
        {
            if (_sink == null) return;
            _sink.ClearHover();
            Sinks.Remove(_sink);
            _sink = null;
        }
    }
}
