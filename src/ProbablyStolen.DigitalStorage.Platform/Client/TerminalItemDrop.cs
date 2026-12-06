using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Stacking;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using UnityEngine;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// Stores items dropped onto the terminal icon. Modules are committed after the native drag finishes so they do not
/// run item-use callbacks. Other items still get their native use where it applies, such as the blue labeler renaming
/// the terminal. The router stores unused tools once the native drop has left them in place.
/// </summary>
internal sealed class TerminalItemDrop
{
    // Hover asks every frame; a network scan per frame is too much for one gesture.
    private const float CacheSeconds = 0.25f;
    private static readonly ConditionalWeakTable<GameItem, TerminalItemDrop> Drops = new();
    private readonly GameItem _terminal;
    private readonly Func<IReadOnlyList<GameItem>, int?, IReadOnlyList<string?>> _storeRefusals;
    private readonly Func<GameItem, int, TerminalInsertionResult> _store;
    private readonly ModText _text;
    private readonly Action<string> _log;
    private GameItem? _cachedItem;
    private int _cachedUnits;
    private int _cachedAmount;
    private string? _cachedRefusal;
    private float _cachedUntil;

    internal TerminalItemDrop(GameItem terminal, Func<IReadOnlyList<GameItem>, int?, IReadOnlyList<string?>> storeRefusals,
        Func<GameItem, int, TerminalInsertionResult> store, ModText text, Action<string> log)
    {
        _terminal = terminal ?? throw new ArgumentNullException(nameof(terminal));
        _storeRefusals = storeRefusals ?? throw new ArgumentNullException(nameof(storeRefusals));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    internal GameItem Terminal => _terminal;

    internal void Attach()
    {
        _terminal.mayItemTargetThisFunc += MayTarget;
        _terminal.canItemTargetThisFunc += CanTarget;
        _terminal.onItemTargetThisFunc += Target;
        Drops.Remove(_terminal);
        Drops.Add(_terminal, this);
    }

    /// <summary>Gets the drop handling of a terminal item, or null for any other item.</summary>
    internal static TerminalItemDrop? Find(GameItem? item) =>
        item != null && Drops.TryGetValue(item, out var drop) ? drop : null;

    /// <summary>Gets whether a drop on the icon is handled as storage.</summary>
    internal bool EndsInStore(GameItem source) => Classify(source) switch
    {
        DropKind.Module => true,
        DropKind.Store => !_terminal.MayStack(source),
        DropKind.Defer => !_terminal.MayStack(source) && !(source.MayTarget(_terminal) && source.CanTarget(_terminal)),
        _ => false
    };

    /// <summary>Gets whether the router stores this source after native drag cleanup.</summary>
    internal bool NeedsFallback(GameItem source) => IsModuleStore(source) ||
        Classify(source) == DropKind.Defer && EndsInStore(source);

    internal bool IsModuleStore(GameItem source) => Classify(source) == DropKind.Module;

    /// <summary>Gets why <paramref name="source"/> could not be stored right now as a text key, or null.</summary>
    internal string? Refusal(GameItem source, int amount)
    {
        if (ReferenceEquals(source, _cachedItem) && source.unitCount == _cachedUnits && amount == _cachedAmount &&
            Time.unscaledTime < _cachedUntil)
        {
            return _cachedRefusal;
        }

        _cachedItem = source;
        _cachedUnits = source.unitCount;
        _cachedAmount = amount;
        _cachedUntil = Time.unscaledTime + CacheSeconds;
        try
        {
            _cachedRefusal = _storeRefusals(new[] { source }, amount)[0];
        }
        catch
        {
            _cachedRefusal = StoreAdmission.UnsupportedKey;
        }

        return _cachedRefusal;
    }

    /// <summary>Gets whether any group member may be worth trying to store; capacity is checked only on release.</summary>
    internal bool AnyPotentiallyStorable(IReadOnlyList<GameItem> items)
    {
        for (var index = 0; index < items.Count; index++)
            if (MayAttemptStorage(items[index])) return true;
        return false;
    }

    internal bool HasNativeAction(IReadOnlyList<GameItem> items)
    {
        for (var index = 0; index < items.Count; index++)
        {
            var source = items[index];
            if (_terminal.MayStack(source)) return true;
            if (Classify(source) == DropKind.Defer && source.MayTarget(_terminal) && source.CanTarget(_terminal)) return true;
        }

        return false;
    }

    internal bool MayAttemptStorage(GameItem source) =>
        EndsInStore(source) && StoreAdmission.Refusal(source) == null;


    /// <summary>Builds the hover tooltip for dragging <paramref name="source"/> over the terminal.</summary>
    internal RichText HoverHint(GameItem source, int amount)
    {
        var refusal = Refusal(source, amount);
        return IsModuleStore(source) && refusal == null
            ? ModuleHint("terminal_module_store_drag_hint", RenderHandler.ColorPalette.LightGreen)
            : TerminalDropHint.Build(_text, 1, refusal == null ? null : source, refusal);
    }

    internal RichText GroupModuleHint() => ModuleHint("terminal_module_store_drag_pending", RenderHandler.ColorPalette.LightGray);

    internal RichText ModuleInstallHint() => ModuleHint("terminal_module_install_drag_hint", RenderHandler.ColorPalette.LightGreen);

    internal RichText ModuleRefusalHint(GameItem source, string refusal) => TerminalDropHint.Build(_text, 1, source, refusal);

    private RichText ModuleHint(string key, RenderHandler.ColorPalette color) => new RichTextBuilder().Add(_text.Get(key), color).Build();

    /// <summary>Stores an item the native drop left in place; returns the refusal key when the requested amount could not be stored.</summary>
    internal string? StoreFallback(GameItem source, int amount) => Store(source, amount, "icon drop fallback");

    // MayTarget/CanTarget need at least one true vote and no false vote across both items and their slots, so a
    // false here would also veto the dragged item's own use on the terminal. Items with a use of their own get a
    // true vote and their own handlers decide; the fallback stores them when their use does not apply.
    private bool MayTarget(GameItem source, GameItem target) => Classify(source) switch
    {
        DropKind.Defer => true,
        DropKind.Store => StoreAdmission.Refusal(source) == null,
        _ => false
    };

    private bool CanTarget(GameItem source, GameItem target)
    {
        var groupDrag = ItemMultiSelectHandler.current?.IsGroupDragging == true;
        return Classify(source) switch
        {
            DropKind.Defer => true,
            DropKind.Store => CanTargetStorage(groupDrag, groupDrag && TerminalItemDropRouter.IsGroupDropInProgress,
                () => StoreAdmission.Refusal(source) == null,
                () => Refusal(source, DraggedAmount(source)) == null),
            _ => false
        };
    }

    internal static bool CanTargetStorage(bool groupDrag, bool groupRelease,
        Func<bool> staticAdmission, Func<bool> capacityAdmission)
    {
        if (staticAdmission == null) throw new ArgumentNullException(nameof(staticAdmission));
        if (capacityAdmission == null) throw new ArgumentNullException(nameof(capacityAdmission));
        // Group hover avoids capacity work; native release keeps the capacity gate before item-use side effects.
        return groupDrag && !groupRelease ? staticAdmission() : capacityAdmission();
    }

    private void Target(GameItem source, GameItem target)
    {
        if (Classify(source) != DropKind.Store) return;
        Store(source, DraggedAmount(source), "icon drop");
    }

    private string? Store(GameItem source, int amount, string label)
    {
        _cachedItem = null;
        string? refusal;
        try
        {
            var result = _store(source, amount);
            _log($"Digital Storage: {label} status={result.Status} units={source.unitCount} dragged={amount} stored={result.StoredAmount}");
            refusal = result.Status == TerminalInsertionStatus.Success && result.StoredAmount >= amount ? null : result.MessageKey;
        }
        catch (Exception error)
        {
            _log($"Digital Storage: {label} failed error={error.GetType().Name}");
            refusal = "terminal_storage_unavailable";
        }
        if (!NativeItemMove.IsSafe(source))
        {
            PlatformLogs.Current?.Transfer.Error("icon_drop_unowned", "icon drop aborted; item ownership is unconfirmed.");
            ItemMove.RequireSafeDrag(false);
        }

        return refusal;
    }

    /// <summary>Gets the quantity the player is dragging; outside a native single drag it is the whole stack.</summary>
    private static int DraggedAmount(GameItem source)
    {
        var drag = ItemMouseDragHandler.current;
        return drag?.IsDraggingItem == true && ReferenceEquals(drag.GetCurrentItem(), source)
            ? NativeTerminalDragAccess.GetAmount(drag)
            : source.unitCount;
    }

    internal static bool IsModule(GameItem source) => source.IsTag(ModuleHelper.MODULE_TAG) ||
        source.IsTag(ModuleHelper.MODULE_TYPE_UNIVERSAL) || source.IsTag(StackingModule.TerminalModuleType);

    private DropKind Classify(GameItem? source)
    {
        if (source == null || ReferenceEquals(source, _terminal)) return DropKind.None;
        if (IsModule(source)) return DropKind.Module;
        if (IsInsideTerminal(source)) return DropKind.None;
        return source.mayThisTargetItemFunc != null || source.mayItemTargetItemFunc != null ? DropKind.Defer : DropKind.Store;
    }

    private bool IsInsideTerminal(GameItem source)
    {
        for (var parent = Owner(source); parent != null; parent = Owner(parent))
        {
            if (ReferenceEquals(parent, _terminal)) return true;
        }

        return false;
    }

    private static GameItem? Owner(GameItem item) =>
        item.parentInventory == null ? null : GraphUtils.FindParentType<GameItem>(item.parentInventory);

    private enum DropKind
    {
        None,
        Module,
        Defer,
        Store
    }
}
