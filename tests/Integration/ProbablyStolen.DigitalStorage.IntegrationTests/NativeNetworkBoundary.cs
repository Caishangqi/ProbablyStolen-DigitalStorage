using System;
using System.Collections.Generic;
using System.Linq;

// Physical boundary doubles for the linked production scanner. They do not simulate native shape or Unity behavior.
internal sealed class GameItemShape
{
    internal int width;
    internal int height;
    internal int globalWidth => width;
    internal int globalHeight => height;
    internal byte GetLocal(int x, int y) => 1;
    internal GameItemShape Clone() => new() { width = width, height = height };
}

internal static class ModHook
{
    private static Action<RichTextBuilder, GameItem>? _tooltip;
    internal static bool ThrowAfterTooltipSubscription { get; set; }
    internal static int TooltipSubscriberCount => _tooltip?.GetInvocationList().Length ?? 0;
    internal static Action<RichTextBuilder, GameItem>? TooltipCallback => _tooltip;
    internal static event Action<RichTextBuilder, GameItem> OnCreateTooltipLate
    {
        add
        {
            _tooltip += value;
            if (ThrowAfterTooltipSubscription) throw new InvalidOperationException("injected hook subscription failure");
        }
        remove { _tooltip -= value; }
    }
    internal static void Reset() { _tooltip = null; ThrowAfterTooltipSubscription = false; }
    internal static void RaiseTooltip(RichTextBuilder builder, GameItem item) => _tooltip?.Invoke(builder, item);
}

internal static class ModuleHelper
{
    internal const string MODULE_STUCK_TAG = "MODULE_STUCK_BOOL";
    internal const string ADDITIONAL_EFFECT_STRING = "ADDITIONAL_EFFECT_STRING";

    public static void CreateModuleTooltip(RichTextBuilder builder, GameItem item)
    {
        if (item.IsTag(ADDITIONAL_EFFECT_STRING))
            builder.AddLine(item.GetTagReadonly(ADDITIONAL_EFFECT_STRING).GetString(), true, RenderHandler.ColorPalette.LightCyan);
    }

    internal static void InitModuleItem(GameItem item, string moduleType, bool isShipModule) =>
        throw new InvalidOperationException("unexpected item initialization");
}

internal static class SaveManager
{
    internal static bool IsDecoding { get; set; }
}

public sealed class TagState
{
    public int valueInt;
    public string valueString = string.Empty;
    public long valueLong = 0;
    public float valueFloat = 0;
    public double valueDouble = 0;
    public bool valueBool = false;
    public string identifier = string.Empty;
    public string identifierName = string.Empty;
    public bool valueEnabled;
    public bool GetBool() => valueEnabled;
    public bool IsEnabled() => valueEnabled;
    public int GetInt() => valueInt;
    internal Func<string>? ReadString { get; set; }
    public string GetString() => ReadString?.Invoke() ?? valueString;
    public TagState Clone() => (TagState)MemberwiseClone();
    public TagState SetString(string value) { valueString = value; return this; }
    public TagState Enable() { valueEnabled = true; return this; }
    public TagState Disable() { valueEnabled = false; return this; }
    public TagState SetInt(int value) { valueInt = value; return this; }
}

public sealed class TagSystem
{
    public Dictionary<string, TagState> dict = new();
    public TagSystem Clone() => new() { dict = new Dictionary<string, TagState>(dict) };
    public void DisableTag(string key) => GetTag(key).Disable();
    public TagState GetTag(string key)
    {
        if (!dict.TryGetValue(key, out var state)) dict[key] = state = new TagState();
        return state;
    }
}

internal static class MachineryHelper
{
    internal const string MACHINERY_DRAWN_POWER = "machinery_drawn_power";
    internal const string MACHINERY_DRAWN_POWER_BASE = "MACHINERY_DRAWN_POWER_BASE";

    internal static void CreateMachineryTooltip(RichTextBuilder builder, GameItem item) =>
        builder.Lines.Add("native_energy");

    internal static void AddTooltipModuleBonus(RichTextBuilder builder, GameItem item) =>
        builder.Lines.Add("module_bonus");
}

public class GameItem : GraphNodeStorage
{
    internal GameItem(string id)
    {
        identifier = id;
        state = new TagSystem();
        Stuck = false;
    }

    internal string identifier;
    public string shortDescription { get; set; } = string.Empty;
    public string flavorText { get; set; } = string.Empty;
    public List<ItemFeature> itemFeatures = new();
    internal TagSystem state;
    internal TagSystem modifiedState = new();
    // The game assembly does not annotate these reference types.
#nullable disable annotations
    internal GameInventory parentInventory;
#nullable restore annotations
    public override List<GraphNodeStorage> parents => parentInventory == null ? new() : new() { parentInventory };
    internal PixelWindow? contentWindow;
    internal readonly List<GameSlotInventory> Slots = new();
    internal int unitCount = 1;
    internal GameItemShape shape = new() { width = 1, height = 2 };
    internal bool Stuck = false;
    internal bool ReceivingModuleBonus = false;
    internal bool ContainerTooltip = false;
    internal GameInventory? ModuleInventory;
    internal bool Owned = true;
    internal Func<bool>? RemovalProbe;
    internal int? RemovalLimit;
    internal Func<string>? ReadIdentityComponent;
    internal ProbablyStolen.DigitalStorage.Api.Stacks.ItemKey? CanonicalIdentity;
    // When set, reading the item's identity fails as an unsupported structure at this place.
    internal string? UnreadableAt;
    internal Func<GameItem, GameItem, bool>? mayStackItemFunc;
    internal Func<GameItem, GameItem, int, int>? maxSlotAmountItemFunc;
    internal ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids.FluidMixture TestLiquid =
        ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids.FluidMixture.Empty;
    internal bool TestUnknownLiquid { get; set; }
    internal Action? AfterTestLiquidWrite { get; set; }
    internal long TestLiquidCapacity = 50_000_000L;
    internal int TagWrites;
    internal Action<string>? BeforeTagWrite { get; set; }
    internal Action<string>? AfterTagWrite { get; set; }
    internal Func<string, TagState, TagState>? ReadTag { get; set; }
    internal int uniqueId = 0;
    internal int GetUniqueID() => uniqueId;
    internal GridShape modifiedShape = new(0, 0);
    internal GameSlotInventory? BatterySlot = null;
    internal Action? AfterPowerDraw = null;
    internal Action<GameItem, GameInventory>? onOneSecondItemFunc = null;
    internal Action<GameItem, GameInventory, SlotMarker?>? onSlotAddItemFunc = (_, _, _) => { };
    internal Action<GameItem, GameInventory, object?>? onSlotRemoveItemFunc;
    internal Func<GameItem, GameItem, bool>? mayItemTargetThisFunc;
    internal Func<GameItem, GameItem, bool>? canItemTargetThisFunc;
    internal Action<GameItem, GameItem>? onItemTargetThisFunc;
    internal string name = string.Empty;
    internal string identifierName = string.Empty;
    internal string spriteAtlasPath = string.Empty;
    internal string spritePath = string.Empty;
    internal string longDescription = string.Empty;
    internal IReadOnlyList<string> itemTypes = Array.Empty<string>();
    internal string GetDisplayName(bool preferCustomName = true) => identifier;
    internal bool AllowDetachedDestroy;
    internal Action? OnValidate { get; set; }
    internal void Validate() => OnValidate?.Invoke();

    internal void Destroy()
    {
        if (AllowDetachedDestroy && parentInventory == null && this is GameItemElement element)
            element.Destroyed = true;
        else
            throw new InvalidOperationException("unexpected item destruction");
    }
    internal void ModifyTag(string key, Action<TagState> change, bool skipValidate = false)
    {
        TagWrites++;
        BeforeTagWrite?.Invoke(key);
        change(state.GetTag(key));
        AfterTagWrite?.Invoke(key);
        // As in the game, only validation rebuilds the derived view; an added tag stays invisible until then.
        if (!skipValidate) modifiedState = state.Clone();
    }
    internal void SyncModifiedState() => modifiedState = state.Clone();
    internal void DisableTag(string tag)
    {
        state.DisableTag(tag);
        modifiedState = state.Clone();
    }

    internal void ValidateShapeState() => throw new InvalidOperationException("unexpected native shape validation");
    public bool MayRemove() => parentInventory != null && (RemovalProbe?.Invoke() ?? true);
    public int MaxNumRemove() => MayRemove() ? Math.Min(RemovalLimit ?? unitCount, unitCount) : 0;
    internal Func<GameItem, SlotMarker?>? StackSlotSearch { get; set; }
    internal SlotMarker? GetStackSlot(GameItem item) =>
        (StackSlotSearch ?? throw new InvalidOperationException("unexpected stack search"))(item);
    internal long GetCurrentValue(bool useMarkup, bool withChild, bool includeEvents, bool forceMarkup, long extraMarketMod) =>
        GetBaseValue();
    internal long GetBaseValue() =>
        (ReadPrice ?? throw new InvalidOperationException("unexpected price read"))();
    internal Func<long>? ReadPrice { get; set; }

    internal List<GameItem> FindAllChildItems() =>
        (ReadChildrenForValue ?? throw new InvalidOperationException("unexpected child valuation walk"))();

    internal Func<List<GameItem>>? ReadChildrenForValue { get; set; }
    internal readonly List<GameItem> Children = new();
    internal Action<GameItem>? onChangeAmountItemFunc = null;
    internal Action<GameItem, GameInventory, SlotMarker>? onSlotChangeAmountItemFunc = null;
    internal long NegotiatedValue { get; set; }
    internal long unitValue { get; set; }
    internal long unitBaseValue { get; set; }
    internal long lateUnitValue { get; set; }
    internal long backupUnitValue { get; set; }
    internal string customText = string.Empty;
    internal bool useSpriteFromMod;
    internal void SetSprite(string atlas, string path) => (spriteAtlasPath, spritePath) = (atlas, path);
    internal long GetNegociatedValue() => NegotiatedValue;
    internal bool MayStack(GameItem other) => mayStackItemFunc?.Invoke(this, other) == true && other.mayStackItemFunc?.Invoke(this, other) == true;
    internal int MaxNumAdd() => maxSlotAmountItemFunc?.Invoke(this, this, 999) ?? 0;
    public override List<GraphNodeStorage> children => new(Slots);


    internal bool IsTag(string tag) => tag == "CONTAINER_TAG" || tag == "CONTAINER_TOOLTIP_TAG"
        ? ContainerTooltip
        : (Stuck && tag == ModuleHelper.MODULE_STUCK_TAG) ||
          (modifiedState.dict.TryGetValue(tag, out var value) && value.valueEnabled);
    internal TagState GetTagReadonly(string tag)
    {
        var value = ReceivingModuleBonus && tag == "IS_RECEIVING_BONUS_FROM_MODULE_BOOL"
            ? new TagState().Enable() : modifiedState.GetTag(tag).Clone();
        return ReadTag?.Invoke(tag, value) ?? value;
    }

    internal List<T> FindAdjacentType<T>() => parentInventory is GameGridInventory grid
        ? grid.Neighbors(this).OfType<T>().ToList()
        : new List<T>();
}

public class ItemFeature
{
    internal ItemFeature(string id) => identifier = id;
    public ItemFeature() : this(string.Empty) { }

    public string identifier;
    public int parentItemUniqueId;
    public string category = string.Empty;
    public int featureType;
    public int valueStage;
    public bool isExposing;
    public ItemCondition? fakeCondition;
    public ItemCondition? realCondition;
    public bool useCondition;
    public bool isExposable = true;
    public bool isPublicHidden;
    public int customIntValue1;
    public bool isDisabled;
    public bool isFeatureMatch;
#pragma warning disable CS0169, CS0414 // Production copies these through reflection, as the game keeps them private.
    private string? publicDisplay;
    private string? actualDisplay;
    private string? removedByTool;
    private int valueModifier;
    private bool initiallyShown = true;
    private bool isFeatureExposed;
    private bool isFeatureDiscovered;
    private bool usePreExposeValue;
    private int preExposeValueModifier;
#pragma warning restore CS0169, CS0414
}

public sealed class ItemCondition
{
    public string? display;
    public string? identifier;
    public int modValue;
    public int modValueDisplay;
    public bool isTransformative;
    public string? category;
    public bool hiddenAsPublic;
    public int customValue;
    public string? onActivateActionId;
    public int compareValue;
}

/// <summary>Stands in for the native graph node base type.</summary>
public class GraphNodeStorage
{
    public virtual List<GraphNodeStorage> parents { get; } = new();
    public virtual List<GraphNodeStorage> children { get; } = new();
}

internal sealed class InventoryRoots : List<GameItem>
{
    internal int SnapshotReads { get; private set; }

    public new GameItem[] ToArray()
    {
        SnapshotReads++;
        return base.ToArray();
    }
}

public class GameInventory : PixelElement
{
    internal string identifier = string.Empty;
    internal GameItem? Owner;
    internal GraphNodeStorage? parent;
    private readonly InventoryRoots _childItems = new();
    internal bool RejectChildItemsReads { get; set; }
    internal int ChildItemsReads { get; private set; }
    internal InventoryRoots childItems
    {
        get
        {
            ChildItemsReads++;
            return RejectChildItemsReads ? throw new InvalidOperationException("unexpected parent inventory enumeration") : _childItems;
        }
    }
    public override List<GraphNodeStorage> children => new(childItems);
#nullable disable annotations
    internal GameItem GetParentItem() => Owner ?? (parent switch
    {
        MachineryPanelRow row => (row.parent as PixelWindow)?.parentItems.FirstOrDefault(),
        PixelWindow window => window.parentItems.FirstOrDefault(),
        _ => null
    });
#nullable restore annotations

    internal Action<GameItem, GameInventory, SlotMarker?>? onSlotAddItemEndFunc;
    internal Action<GameItem, GameInventory, SlotMarker?>? onSlotRemoveItemEndFunc;
    internal Action<GameItem, GameInventory, SlotMarker?>? onSlotChangeAmountItemFunc;
    internal SlotMarker GetIncompleteItemInventorySlot(GameItem item) => new(this, item);
    internal Action<GameItem, GameInventory, object?>? onSlotAddItemFunc = null;
    internal Action<GameItem>? BeforeExpel = null;
    internal Action<GameItem>? AfterExpel = null;
    internal Action<GameItem>? BeforeAccept = null;
    internal Action<GameItem>? AfterAccept = null;
    internal bool IsRemoveLocked() => false;
    internal bool InsertLocked { get; set; }
    internal bool Visible { get; set; }
    internal bool Alive { get; set; } = true;
    internal bool IsInsertLocked() => InsertLocked;

    internal void Place(GameItem item)
    {
        if (item.parentInventory is { } previous) previous.Remove(item);
        item.parentInventory = this;
        childItems.Add(item);
        if (this is GameSlotInventory slot && slot.childItem == null) slot.childItem = item;
    }

    internal bool Expel(GameItem item)
    {
        if (!ReferenceEquals(item.parentInventory, this) || !childItems.Contains(item)) return false;
        BeforeExpel?.Invoke(item);
        item.onSlotRemoveItemFunc?.Invoke(item, this, null);
        Remove(item);
        onSlotRemoveItemEndFunc?.Invoke(item, this, null);
        AfterExpel?.Invoke(item);
        return true;
    }

    internal bool UncheckedAccept(GameItem item)
    {
        if (item.parentInventory != null || childItems.Contains(item) || this is GameSlotInventory { childItem: not null })
            throw new InvalidOperationException("test inventory requires a detached item and a free slot");
        BeforeAccept?.Invoke(item);
        onSlotAddItemFunc?.Invoke(item, this, null);
        childItems.Add(item);
        if (item.parentInventory == null) item.parentInventory = this;
        if (this is GameSlotInventory slot && slot.childItem == null) slot.childItem = item;
        item.onSlotAddItemFunc?.Invoke(item, this, null);
        onSlotAddItemEndFunc?.Invoke(item, this, null);
        AfterAccept?.Invoke(item);
        return true;
    }

    internal virtual SlotMarker? TryFindOneValidInventorySlot(GameItem item) =>
        throw new InvalidOperationException("unexpected native automatic placement");

    internal virtual SlotMarker? TryInventorySlot(GameItem item, int count, GridShape shape, TagSystem tags) =>
        throw new InvalidOperationException("unexpected native inventory search");

    internal SlotMarker? TryInventorySlot(GameItem item, int count, int center, GridShape shape, TagSystem tags) =>
        throw new InvalidOperationException("unexpected native point placement");

    private void Remove(GameItem item)
    {
        childItems.Remove(item);
        if (this is GameSlotInventory slot && ReferenceEquals(slot.childItem, item)) slot.childItem = null;
        item.parentInventory = null;
    }
}

public class GameGridInventory : GameInventory
{
    public GameGridInventory() { }

    internal GameGridInventory(int width, int height) => inventoryShape = new GameItemShape { width = width, height = height };

    internal GameGridInventory SetMachineryStyle() => this;
    internal bool overrideLockInsert;
    internal GameItemShape inventoryShape = new();
    internal Func<GameItem, GameInventory, bool>? mayInventoryRemoveItemFunc;
    internal Func<GameItem, GameInventory, object?, int>? maxSlotRemoveItemFunc;
    internal Func<GameItem, GameInventory, object?, bool>? mayActivateSlotItemFunc;
    internal Func<GameItem, GameInventory, object?, bool>? canActivateSlotItemFunc;
    internal Func<GameItem, bool>? PlacementProbe = null;
    internal bool MayHaveValidInventorySlot(GameItem item) => PlacementProbe?.Invoke(item) != false;
    internal bool CheckShapePlacement(GameItem item, GridShape shape, List<GameItem> ignored) =>
        PlacementProbe?.Invoke(item) != false && childItems.All(root => ReferenceEquals(root, item) ||
            root.modifiedShape.minX != shape.minX || root.modifiedShape.minY != shape.minY);
    internal Func<GameItem, SlotMarker?>? SlotSearch { get; set; }
    internal Func<GameItem, int, GridShape, SlotMarker?>? ShapedSlotSearch { get; set; }
    internal override SlotMarker? TryInventorySlot(GameItem item, int count, GridShape shape, TagSystem tags) =>
        (ShapedSlotSearch ?? throw new InvalidOperationException("unexpected native shaped slot search"))(item, count, shape);
    internal override SlotMarker? TryFindOneValidInventorySlot(GameItem item) =>
        TryFindOneValidInventorySlot(item, keepOrientation: false);
    internal SlotMarker? TryFindOneValidInventorySlot(GameItem item, bool keepOrientation) =>
        (SlotSearch ?? throw new InvalidOperationException("unexpected native grid search"))(item);
    private readonly List<(GameItem First, GameItem Second)> _contacts = new();
    internal int NeighborScans { get; private set; }

    internal void Touch(GameItem first, GameItem second) => _contacts.Add((first, second));

    internal void Separate(GameItem item) =>
        _contacts.RemoveAll(contact => ReferenceEquals(contact.First, item) || ReferenceEquals(contact.Second, item));

    internal IEnumerable<GameItem> Neighbors(GameItem item)
    {
        NeighborScans++;
        foreach (var (first, second) in _contacts)
        {
            if (ReferenceEquals(first, item))
            {
                yield return second;
            }
            else if (ReferenceEquals(second, item))
            {
                yield return first;
            }
        }
    }
}

internal class GameGridScrollableInventory : GameInventory { public bool alwaysStack; }

internal sealed class GameSlotInventory : GameInventory
{
    internal GameItem? childItem;
    internal Func<GameItem, bool>? AdmissionProbe { get; set; }
    internal bool MayHaveValidInventorySlot(GameItem item) =>
        (AdmissionProbe ?? throw new InvalidOperationException("unexpected single-slot admission probe"))(item);
    internal override SlotMarker? TryFindOneValidInventorySlot(GameItem item) =>
        childItem == null && AdmissionProbe?.Invoke(item) != false ? new SlotMarker(this) : null;
}

internal static class GeneralHelper
{
    internal const string CONFIGURE_TAG = "CONFIGURE_TAG";
    internal static bool IsItemOwned(GameItem item) => item.Owned;
    internal static bool IsItemEffectivelyOwned(GameItem item) => item.Owned;
    internal static bool IsDisplayOnly(GameItem item) => item.IsTag("DISPLAY_ONLY_TAG");
    internal static bool IsItemLocked(GameItem item) => item.IsTag("LOCKED_TAG");
    internal static bool MayOwnershipAcceptItem(GameItem item, GameInventory inventory) => item.Owned;
    internal static bool MayPlayerInsertInto(GameInventory inventory) => inventory.GetParentItem()?.Owned != false;
}

internal static class GraphUtils
{
    internal static Action<GameInventory?, GameItem>? EmporiumAdded;
    internal static void EmporiumTryAdd(GameInventory? target, GameItem item) =>
        (EmporiumAdded ?? throw new InvalidOperationException("unexpected store placement"))(target, item);

    internal static T? FindParentType<T>(GameInventory inventory) where T : class => inventory.GetParentItem() as T;
    internal static bool FindParentEquals(GameInventory inventory, GraphNodeStorage root)
    {
        var pending = new Queue<GraphNodeStorage>();
        if (inventory.parent is { } first) pending.Enqueue(first);
        while (pending.TryDequeue(out var node))
        {
            if (ReferenceEquals(node, root)) return true;
            if (node is GameInventory { parent: { } next }) pending.Enqueue(next);
            else if (node is PixelWindow window)
                foreach (var owner in window.parentItems) pending.Enqueue(owner);
            else
                foreach (var parent in node.parents) pending.Enqueue(parent);
        }
        return false;
    }

    internal static List<T> FindAllChildrenType<T>(GameItem item) =>
        item.Slots.OfType<T>().Concat(item.Children.OfType<T>()).ToList();

    /// <summary>Walks a grid the way the game does: through every item and, for storage cells, their pages.</summary>
    internal static List<T> FindAllChildrenType<T>(GameGridInventory scope) where T : class
    {
        var found = new List<T>();
        foreach (var item in scope.childItems)
        {
            if (item is T match) found.Add(match);
            var tabs = ProbablyStolen.DigitalStorage.Platform.Storage.CellPages.Tabs(item);
            for (var index = 0; index < (tabs?.count ?? 0); index++)
                if (tabs!.GetTabInventory(index) is GameGridInventory page) found.AddRange(FindAllChildrenType<T>(page));
        }

        return found;
    }

    internal static List<T> FindAllChildrenType<T>(GraphNodeStorage scope, Func<T, bool> matches) where T : class =>
        ((GameInventory)scope).childItems.OfType<T>().Where(matches).ToList();

    /// <summary>Records native transfer calls; returns the units that did not move, as the game does.</summary>
    internal static readonly List<(GraphNodeStorage? Node, GameItem? Item, int Amount)> NativeTransfers = new();

    internal static int NativeRemaining { get; set; }

    internal static int TryAcceptAll(GraphNodeStorage? node, GameItem? item, int amount = -1)
    {
        NativeTransfers.Add((node, item, amount));
        return NativeRemaining;
    }
}

namespace ProbablyStolen.DigitalStorage.Platform.Client
{
    internal static class CellContentWindow
    {
        internal const string BayPrefix = "digital_storage.cell_bay.";
        internal const string SlotId = "digital_storage.component_slot";

        internal static GameItem? Component(GameItem host) =>
            host.Slots.FirstOrDefault(slot => slot.identifier == SlotId)?.childItem;

        internal static bool IsMounted(GameItem host) =>
            host.parentInventory?.identifier?.StartsWith(BayPrefix, System.StringComparison.Ordinal) == true ||
            ProbablyStolen.DigitalStorage.Platform.Content.IoPortItem.IsCellInBay(host);

        internal static ProbablyStolen.DigitalStorage.Common.Contracts.StorageContentsState StorageState(GameItem host) =>
            ProbablyStolen.DigitalStorage.Common.Contracts.StorageContentsState.Unavailable;

        internal static int ExpansionStage(GameItem host) => 0;

        internal static bool HasModules(GameItem host) => false;

        internal static bool HasPartitionRules(GameItem host) => false;
    }
}

namespace ProbablyStolen.DigitalStorage.Platform.Content
{
    internal static class ControllerItem
    {
        internal const string ItemId = "digital_storage.storage_network_controller";
    }

    internal static class DriveItem
    {
        internal const string ItemId = "digital_storage.storage_drive";
    }

    internal static class TerminalItem
    {
        internal const string ItemId = "digital_storage.storage_terminal";
    }
}
