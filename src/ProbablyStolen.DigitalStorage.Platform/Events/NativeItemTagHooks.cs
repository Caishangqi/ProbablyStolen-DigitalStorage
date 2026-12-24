using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Platform.Native;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Events;

/// <summary>Routes native tag write hooks to the enabled composition's event bus.</summary>
internal sealed class NativeItemTagHooks : IDisposable
{
    private const int MaxTouched = 256;
    private static NativeItemTagHooks? _current;
    private readonly StorageEventBus _events;
    private readonly Func<bool> _paused;
    private readonly int _mainThread = Environment.CurrentManagedThreadId;
    private readonly HashSet<TagSystem> _touched = new(ReferenceEquality<TagSystem>.Instance);

    private NativeItemTagHooks(StorageEventBus events, Func<bool> paused)
    {
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _paused = paused ?? throw new ArgumentNullException(nameof(paused));
    }

    internal static NativeItemTagHooks Attach(StorageEventBus events, Func<bool> paused)
    {
        if (_current != null) throw new InvalidOperationException("Item tag hooks are already attached.");
        return _current = new NativeItemTagHooks(events, paused);
    }

    internal static void TagWritten(GameItem item)
    {
        if (_current is { CanReport: true } hooks) hooks._events.Post(new ItemTagsChanged(item));
    }

    /// <summary>
    /// Reads the number of a liquid tag before a write, or null for any other tag. Every tag write in the game comes
    /// through here, so other tags leave after two string checks.
    /// </summary>
    internal static int? FluidBefore(GameItem item, string? tag) =>
        tag != null && NativeLiquidTags.IsVolume(tag) && _current is { CanReport: true } ? ReadNumber(item, tag) : null;

    internal static void FluidAfter(GameItem item, string? tag, int? before)
    {
        if (before is { } previous && _current is { CanReport: true } hooks && ReadNumber(item, tag!) != previous)
            hooks._events.Post(new FluidContentsChanged(item));
    }

    // GetTag creates absent entries, so reading goes through the state dictionary.
    private static int ReadNumber(GameItem item, string tag) =>
        item.state?.dict is { } tags && tags.TryGetValue(tag, out var state) && state != null ? state.GetInt() : 0;

    // Generic tag writes share this native lookup. Reads can also reach it, so wait for validation of the same state.
    internal static void EnumTagTouched(TagSystem tags)
    {
        if (_current is not { CanReport: true } hooks) return;
        if (hooks._touched.Count >= MaxTouched) hooks._touched.Clear();
        hooks._touched.Add(tags);
    }

    internal static void ShapeStateValidated(GameItem item)
    {
        if (_current is not { } hooks || Environment.CurrentManagedThreadId != hooks._mainThread ||
            hooks._touched.Count == 0 || item.state is not { } tags || !hooks._touched.Remove(tags)) return;
        if (!hooks._paused()) hooks._events.Post(new ItemTagsChanged(item));
    }

    internal void Reset() => _touched.Clear();

    public void Dispose()
    {
        if (ReferenceEquals(_current, this)) _current = null;
        Reset();
    }

    private bool CanReport => Environment.CurrentManagedThreadId == _mainThread && !_paused();
}
