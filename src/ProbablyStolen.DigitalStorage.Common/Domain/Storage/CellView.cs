using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Upgrades;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage;

/// <summary>Whether a cell accepts new items.</summary>
public enum CellWriteState
{
    /// <summary>The cell accepts and releases items.</summary>
    Writable = 0,

    /// <summary>The cell only allows extraction.</summary>
    ExtractOnly = 1
}

/// <summary>Projection of one page: its geometry and which roots it holds.</summary>
/// <remarks>
/// Strip pages track the type and units counted in each occupied slot, so roots of one type are found without reading
/// every item and one changed root can be recounted on its own; anchor and legacy pages only count their roots.
/// </remarks>
public sealed class PageView
{
    private readonly bool[]? _occupied;
    private readonly ItemKey?[]? _keys;
    private readonly long[]? _units;

    private PageView(PageGeometry geometry, bool[]? occupied, ItemKey?[]? keys, long[]? units, int rootCount, bool isProtected)
    {
        Geometry = geometry;
        _occupied = occupied;
        _keys = keys;
        _units = units;
        RootCount = rootCount;
        IsProtected = isProtected;
    }

    /// <summary>Creates a strip page projection.</summary>
    /// <exception cref="ArgumentException">The geometry is not a strip page, or a slot is outside it or repeated.</exception>
    public static PageView Strip(PageGeometry geometry, IEnumerable<int> occupiedSlots)
    {
        if (occupiedSlots == null) throw new ArgumentNullException(nameof(occupiedSlots));
        return Strip(geometry, occupiedSlots.Select(slot => (slot, (ItemKey?)null, 0L)));
    }

    /// <summary>Creates a strip page projection that also records the type and units held in each occupied slot.</summary>
    /// <exception cref="ArgumentException">
    /// The geometry is not a strip page, a slot is outside it or repeated, or a slot with a type has no units or the
    /// other way around.
    /// </exception>
    public static PageView Strip(PageGeometry geometry, IEnumerable<(int Slot, ItemKey? Key, long Units)> occupiedSlots)
    {
        if (occupiedSlots == null) throw new ArgumentNullException(nameof(occupiedSlots));
        var slots = occupiedSlots.ToArray();
        return StripWithRootCount(geometry, slots, slots.Length);
    }

    internal static PageView StripWithRootCount(PageGeometry geometry,
        IEnumerable<(int Slot, ItemKey? Key, long Units)> occupiedSlots, int rootCount)
    {
        if (geometry.Kind != PageKind.Strip) throw new ArgumentException("Only strip pages have slots.", nameof(geometry));
        if (occupiedSlots == null) throw new ArgumentNullException(nameof(occupiedSlots));
        if (rootCount < 0) throw new ArgumentOutOfRangeException(nameof(rootCount));
        var occupied = new bool[geometry.SlotCount];
        var keys = new ItemKey?[geometry.SlotCount];
        var counts = new long[geometry.SlotCount];
        foreach (var (slot, key, units) in occupiedSlots)
        {
            if (slot < 0 || slot >= occupied.Length || occupied[slot])
                throw new ArgumentException($"Slot {slot} is outside the page or repeated.", nameof(occupiedSlots));
            RequireUnits(key, units);
            occupied[slot] = true;
            keys[slot] = key;
            counts[slot] = units;
        }
        return new PageView(geometry, occupied, keys, counts, rootCount, isProtected: false);
    }

    /// <summary>Creates an anchor or legacy page projection holding <paramref name="rootCount"/> roots.</summary>
    /// <exception cref="ArgumentException">The geometry is a strip page or the count is negative.</exception>
    public static PageView Unslotted(PageGeometry geometry, int rootCount)
    {
        if (geometry.Kind == PageKind.Strip) throw new ArgumentException("Strip pages track slots.", nameof(geometry));
        if (rootCount < 0) throw new ArgumentException("A root count cannot be negative.", nameof(rootCount));
        return new PageView(geometry, null, null, null, rootCount, isProtected: false);
    }

    /// <summary>Creates a page whose structure is known but whose roots are protected from inventory operations.</summary>
    public static PageView Protected(PageGeometry geometry, int rootCount)
    {
        if (rootCount < 0) throw new ArgumentOutOfRangeException(nameof(rootCount));
        return new PageView(geometry, null, null, null, rootCount, isProtected: true);
    }

    /// <summary>Gets whether this page is structurally known but excluded from inventory operations.</summary>
    public bool IsProtected { get; }

    /// <summary>Gets the page geometry.</summary>
    public PageGeometry Geometry { get; }

    /// <summary>Gets the page role.</summary>
    public PageKind Kind => Geometry.Kind;

    /// <summary>Gets the number of item roots on the page.</summary>
    public int RootCount { get; private set; }

    /// <summary>Gets whether the page holds no item root.</summary>
    public bool IsEmpty => RootCount == 0;

    /// <summary>Gets whether a strip slot is occupied; always false for anchor and legacy pages.</summary>
    public bool IsOccupied(int slot) => _occupied != null && slot >= 0 && slot < _occupied.Length && _occupied[slot];

    /// <summary>Gets the type recorded in an occupied strip slot, or null when it is free, unknown or not a strip slot.</summary>
    public ItemKey? KeyAt(int slot) => IsOccupied(slot) ? _keys![slot] : null;

    /// <summary>Gets the units counted for an occupied strip slot, or zero when its type is not recorded.</summary>
    public long UnitsAt(int slot) => IsOccupied(slot) ? _units![slot] : 0;

    /// <summary>Gets the lowest free strip slot, or -1 when the page is full or not a strip page.</summary>
    public int FirstFreeSlot()
    {
        if (_occupied == null) return -1;
        for (var slot = 0; slot < _occupied.Length; slot++)
            if (!_occupied[slot]) return slot;
        return -1;
    }

    internal PageView Clone() => new(Geometry, (bool[]?)_occupied?.Clone(), (ItemKey?[]?)_keys?.Clone(),
        (long[]?)_units?.Clone(), RootCount, IsProtected);

    internal void Occupy(int slot, ItemKey? key, long units)
    {
        RequireUnits(key, units);
        if (_occupied == null || slot < 0 || slot >= _occupied.Length || _occupied[slot])
            throw new InvalidOperationException($"Slot {slot} is not free on this page.");
        _occupied[slot] = true;
        _keys![slot] = key;
        _units![slot] = units;
        RootCount++;
    }

    /// <summary>
    /// Replaces what the slot of a root that stays in place counts, in the page and in the cell's usage: the recorded
    /// units leave and the root's current type and units enter. A null type stops counting the root but keeps its slot
    /// taken.
    /// </summary>
    /// <exception cref="InvalidOperationException">The slot has no recorded type.</exception>
    internal void Recount(int slot, ItemKey? key, long units, CellUsage usage)
    {
        RequireUnits(key, units);
        var recorded = KeyAt(slot) ?? throw new InvalidOperationException($"Slot {slot} has no recorded type on this page.");
        var size = Geometry.SlotSize;
        var area = CellUsage.AreaOf(size, units);
        usage.Remove(recorded, _units![slot], CellUsage.AreaOf(size, _units[slot]));
        if (key != null) usage.Add(key, units, area);
        _keys![slot] = key;
        _units[slot] = units;
    }

    internal void Release(int slot)
    {
        if (_occupied == null)
        {
            if (slot != -1 || RootCount == 0) throw new InvalidOperationException("The page holds no such root.");
        }
        else
        {
            if (slot < 0 || slot >= _occupied.Length || !_occupied[slot])
                throw new InvalidOperationException($"Slot {slot} is not occupied on this page.");
            _occupied[slot] = false;
            _keys![slot] = null;
            _units![slot] = 0;
        }

        RootCount--;
    }

    private static void RequireUnits(ItemKey? key, long units)
    {
        if (key == null ? units != 0 : units <= 0)
            throw new ArgumentException("A slot counts units exactly when its type is recorded.", nameof(units));
    }
}

/// <summary>
/// Projection of one storage cell: its pages with the type in each strip slot, and per-type usage. Moves update it in
/// place after they are verified, so the page contents can be kept between operations as long as the pages they
/// describe have not changed in any other way.
/// </summary>
public sealed class CellView
{
    private readonly List<PageView> _pages;
    private readonly Dictionary<BoundingSize, List<int>> _chains = new();

    /// <summary>Creates a cell projection.</summary>
    /// <exception cref="ArgumentException">The pages do not start with the anchor or either limit is not positive.</exception>
    public CellView(CellRules rules, int storageTypeLimit, int partitionRuleLimit, IEnumerable<PageView> pages, CellUsage usage,
        CellPartition partition, CellWriteState writeState = CellWriteState.Writable,
        IUpgradeInventory? upgrades = null)
    {
        Upgrades = upgrades ?? UpgradeInventory.Empty;
        Rules = rules ?? throw new ArgumentNullException(nameof(rules));
        if (storageTypeLimit < 1) throw new ArgumentException("A type limit is positive.", nameof(storageTypeLimit));
        if (partitionRuleLimit < 1) throw new ArgumentException("A rule limit is positive.", nameof(partitionRuleLimit));
        StorageTypeLimit = storageTypeLimit;
        PartitionRuleLimit = partitionRuleLimit;
        _pages = (pages ?? throw new ArgumentNullException(nameof(pages))).ToList();
        if (_pages.Count == 0 || _pages.Any(page => page == null) || _pages[0].Kind != PageKind.Anchor ||
            _pages.Skip(1).Any(page => page.Kind == PageKind.Anchor))
            throw new ArgumentException("Page 0, and only page 0, is the anchor.", nameof(pages));
        for (var index = 0; index < _pages.Count; index++) Index(index);
        Usage = usage ?? throw new ArgumentNullException(nameof(usage));
        Partition = partition ?? throw new ArgumentNullException(nameof(partition));
        WriteState = writeState;
    }

    /// <summary>Gets the tier page rules.</summary>
    public CellRules Rules { get; }

    /// <summary>Gets the effective limit on stored item types.</summary>
    public int StorageTypeLimit { get; }

    /// <summary>Gets the retained limit for item partition rules.</summary>
    public int PartitionRuleLimit { get; }

    /// <summary>Gets the pages in native page order.</summary>
    public IReadOnlyList<PageView> Pages => _pages;

    /// <summary>Gets the stored units and area units.</summary>
    public CellUsage Usage { get; }

    /// <summary>Gets the partition filter.</summary>
    public CellPartition Partition { get; }

    /// <summary>Gets the installed modules.</summary>
    public IUpgradeInventory Upgrades { get; }

    /// <summary>Gets whether an equal distribution module limits each type to an equal share.</summary>
    public bool EqualDistribution => Upgrades.IsInstalled(CellModuleKind.EqualDistribution);

    /// <summary>Gets whether the cell accepts new items.</summary>
    public CellWriteState WriteState { get; }

    /// <summary>Gets the number of stored types.</summary>
    public int TypeCount => Usage.TypeCount;

    /// <summary>Gets whether this cell stores a type.</summary>
    public bool Contains(ItemKey key) => Usage.Contains(key);

    /// <summary>Area units billed per byte.</summary>
    public const int AreaUnitsPerByte = 8;

    /// <summary>Gets the bytes stored types cost: <c>ceil(types * typeBudget / typeLimit)</c>.</summary>
    public static long TypeBytes(long types, long typeBudget, int typeLimit)
    {
        if (types < 0 || typeBudget < 0) throw new ArgumentOutOfRangeException(nameof(types));
        if (typeLimit < 1) throw new ArgumentOutOfRangeException(nameof(typeLimit), typeLimit, "A type limit is positive.");
        return checked((types * typeBudget + typeLimit - 1) / typeLimit);
    }

    /// <summary>
    /// Gets used bytes: <c>ceil(types * typeBudget / typeLimit) + ceil(areaUnits / 8)</c>.
    /// </summary>
    public static long UsedBytes(int types, long areaUnits, long typeBudget, int typeLimit)
    {
        if (areaUnits < 0) throw new ArgumentOutOfRangeException(nameof(areaUnits));
        return checked(TypeBytes(types, typeBudget, typeLimit) + (areaUnits + AreaUnitsPerByte - 1) / AreaUnitsPerByte);
    }

    /// <summary>Gets the bytes this cell uses now.</summary>
    public long UsedBytes() => UsedBytes(TypeCount, Usage.AreaUnits, Rules.Tier.GetTypeBudget(), StorageTypeLimit);

    /// <summary>Gets an independent copy for simulation; changes to the copy never reach this view.</summary>
    public CellView Clone() => new(Rules, StorageTypeLimit, PartitionRuleLimit, _pages.Select(page => page.Clone()), Usage.Clone(), Partition,
        WriteState, Upgrades);

    /// <summary>Gets the strip slot a root occupies, or -1 for anchor and legacy pages.</summary>
    /// <exception cref="ArgumentException">The position is not a slot origin of a strip page.</exception>
    public int SlotAt(int page, int x, int y)
    {
        var view = PageAt(page);
        if (view.Kind != PageKind.Strip) return -1;
        var slot = StripLayout.SlotIndexAt(view.Geometry, x, y);
        return slot >= 0 ? slot : throw new ArgumentException($"({x},{y}) is not a slot origin on page {page}.");
    }

    /// <summary>Gets the strip pages for one slot size in page order, whatever their slot count.</summary>
    public IReadOnlyList<int> ChainOf(BoundingSize size) =>
        _chains.TryGetValue(size, out var chain) ? chain : (IReadOnlyList<int>)Array.Empty<int>();

    /// <summary>Records a newly appended page and returns its index.</summary>
    /// <exception cref="ArgumentException">The page is an anchor page.</exception>
    public int AppendPage(PageGeometry page)
    {
        if (page.Kind == PageKind.Anchor) throw new ArgumentException("Only page 0 may be the anchor.", nameof(page));
        if (_pages.Count >= LayoutDescriptor.MaxPages) throw new InvalidOperationException("The cell is at the descriptor page limit.");
        _pages.Add(page.Kind == PageKind.Strip ? PageView.Strip(page, Array.Empty<int>()) : PageView.Unslotted(page, 0));
        Index(_pages.Count - 1);
        return _pages.Count - 1;
    }

    /// <summary>Records a root stored in a strip slot.</summary>
    public void RecordStored(int page, int slot, ItemKey key, long units, BoundingSize size)
    {
        var area = CellUsage.AreaOf(size, units);
        PageAt(page).Occupy(slot, key, units);
        try
        {
            Usage.Add(key, units, area);
        }
        catch
        {
            _pages[page].Release(slot);
            throw;
        }
    }

    /// <summary>
    /// Records units leaving a root that stays in place; <paramref name="slot"/> is -1 for anchor and legacy pages. A
    /// strip slot counts <paramref name="remaining"/> units afterwards, whatever it counted before.
    /// </summary>
    public void RecordUnitsRemoved(int page, int slot, ItemKey key, long removed, long remaining, BoundingSize size)
    {
        var view = PageAt(page);
        if (view.KeyAt(slot) is { } recorded) view.Recount(slot, recorded, remaining, Usage);
        else Usage.RemoveUnits(key, removed, CellUsage.AreaOf(size, removed));
    }

    /// <summary>
    /// Records a root leaving a page; <paramref name="slot"/> is -1 for anchor and legacy pages. A strip slot gives
    /// back what it counted, which a change to the root that nothing reported can make differ from
    /// <paramref name="key"/> and <paramref name="units"/>.
    /// </summary>
    public void RecordRemoved(int page, int slot, ItemKey key, long units, BoundingSize size)
    {
        if (PageAt(page).KeyAt(slot) is { } recorded) (key, units) = (recorded, _pages[page].UnitsAt(slot));
        var area = CellUsage.AreaOf(size, units);
        Usage.Remove(key, units, area);
        try
        {
            PageAt(page).Release(slot);
        }
        catch
        {
            Usage.Add(key, units, area);
            throw;
        }
    }

    /// <summary>Gets the type recorded in a strip slot, or null when it is free, unknown or not a strip slot.</summary>
    public ItemKey? KeyAt(int page, int slot) => PageAt(page).KeyAt(slot);

    private PageView PageAt(int page) =>
        page >= 0 && page < _pages.Count ? _pages[page] : throw new ArgumentOutOfRangeException(nameof(page));

    private void Index(int index)
    {
        var page = _pages[index];
        if (page.Kind != PageKind.Strip) return;
        if (!_chains.TryGetValue(page.Geometry.SlotSize, out var chain))
            _chains[page.Geometry.SlotSize] = chain = new List<int>();
        chain.Add(index);
    }
}
