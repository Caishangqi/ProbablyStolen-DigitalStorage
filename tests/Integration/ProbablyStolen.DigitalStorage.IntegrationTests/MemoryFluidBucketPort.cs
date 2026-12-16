using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

/// <summary>Buckets kept in memory, with switches that make the native side refuse or misreport.</summary>
internal sealed class MemoryFluidBucketPort : IFluidBucketPort
{
    private readonly Dictionary<int, List<MemoryBucket>> _bound = new();

    internal int Spares { get; set; }

    internal int Allocated { get; private set; }

    internal int Released { get; private set; }

    internal bool RefuseAllocate { get; set; }

    internal bool RefuseGrow { get; set; }

    internal bool RefuseWrites { get; set; }

    internal bool MisreportWrites { get; set; }

    internal bool RefuseRelease { get; set; }

    /// <summary>Makes every release report that the record may have changed.</summary>
    internal bool UncertainRelease { get; set; }

    /// <summary>What a spare holds when it is bound; a real spare holds nothing.</summary>
    internal FluidMixture SpareContents { get; set; } = FluidMixture.Empty;

    /// <summary>Makes buckets bound from now on refuse every write.</summary>
    internal bool NewBucketsRefuseWrites { get; set; }

    /// <summary>Gives the slot one bucket holding <paramref name="contents"/>, replacing any it had.</summary>
    internal MemoryBucket Fill(int slotId, FluidMixture contents, long capacity = FluidBucketCapacity.Initial)
    {
        _bound.Remove(slotId);
        return AddBucket(slotId, contents, capacity);
    }

    /// <summary>Adds a bucket holding <paramref name="contents"/> after the slot's other buckets.</summary>
    internal MemoryBucket AddBucket(int slotId, FluidMixture contents, long capacity = FluidBucketCapacity.Initial)
    {
        var bucket = new MemoryBucket(this, capacity) { Contents = contents };
        BucketsOf(slotId).Add(bucket);
        return bucket;
    }

    internal FluidMixture ContentsOf(int slotId) =>
        FluidBucketSplit.Combine(_bound.TryGetValue(slotId, out var buckets) ? buckets.Select(bucket => bucket.Contents) : Enumerable.Empty<FluidMixture>());

    internal bool IsBound(int slotId) => _bound.ContainsKey(slotId);

    internal long CapacityOf(int slotId) => _bound[slotId].Sum(bucket => bucket.Capacity);

    internal IReadOnlyList<MemoryBucket> Buckets(int slotId) =>
        _bound.TryGetValue(slotId, out var buckets) ? buckets : new List<MemoryBucket>();

    public bool TryOpen(FluidSlotRef slot, out IReadOnlyList<IFluidEndpoint> buckets)
    {
        buckets = Buckets(slot.SlotId).ToArray();
        return true;
    }

    public bool TryOpenSnapshot(out IReadOnlyDictionary<int, IReadOnlyList<IFluidEndpoint>> buckets)
    {
        buckets = _bound.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<IFluidEndpoint>)pair.Value.ToArray());
        return true;
    }

    public FluidPortOutcome BindSpare(FluidSlotRef slot)
    {
        if (Spares == 0) return FluidPortOutcome.NoSpare;
        Spares--;
        BucketsOf(slot.SlotId).Add(new MemoryBucket(this, FluidBucketCapacity.Initial)
        {
            Contents = SpareContents,
            RefusesWrites = NewBucketsRefuseWrites,
        });
        return FluidPortOutcome.Done;
    }

    public FluidPortOutcome AllocateBucket(FluidSlotRef slot)
    {
        if (RefuseAllocate) return FluidPortOutcome.Refused;
        Allocated++;
        BucketsOf(slot.SlotId).Add(new MemoryBucket(this, FluidBucketCapacity.Initial) { RefusesWrites = NewBucketsRefuseWrites });
        return FluidPortOutcome.Done;
    }

    public FluidPortOutcome EnsureCapacity(FluidSlotRef slot, int bucket, long capacityMicroliters)
    {
        if (RefuseGrow) return FluidPortOutcome.Refused;
        var target = _bound[slot.SlotId][bucket];
        if (target.Capacity < capacityMicroliters) target.Capacity = capacityMicroliters;
        return FluidPortOutcome.Done;
    }

    public FluidPortOutcome ReleaseBucket(FluidSlotRef slot)
    {
        if (UncertainRelease) return FluidPortOutcome.Uncertain;
        if (RefuseRelease || !_bound.TryGetValue(slot.SlotId, out var buckets)) return FluidPortOutcome.Refused;
        if (!buckets[buckets.Count - 1].Contents.IsEmpty) return FluidPortOutcome.Uncertain;
        buckets.RemoveAt(buckets.Count - 1);
        if (buckets.Count == 0) _bound.Remove(slot.SlotId);
        Spares++;
        Released++;
        return FluidPortOutcome.Done;
    }

    private List<MemoryBucket> BucketsOf(int slotId)
    {
        if (!_bound.TryGetValue(slotId, out var buckets)) _bound[slotId] = buckets = new List<MemoryBucket>();
        return buckets;
    }

    internal sealed class MemoryBucket : IFluidEndpoint
    {
        private readonly MemoryFluidBucketPort _port;

        internal MemoryBucket(MemoryFluidBucketPort port, long capacity)
        {
            _port = port;
            Capacity = capacity;
        }

        internal FluidMixture Contents { get; set; } = FluidMixture.Empty;

        internal long Capacity { get; set; }

        internal bool RefusesWrites { get; set; }

        /// <summary>Gets or sets how many more writes this bucket accepts; null for no limit.</summary>
        internal int? WritesLeft { get; set; }

        /// <summary>Makes a refused write change the bucket anyway.</summary>
        internal bool ChangesWhenRefusing { get; set; }

        public FluidMixture Read() => Contents;

        public long GetCapacity() => Capacity;

        public FluidWriteOutcome Write(FluidMixture next)
        {
            if (_port.RefuseWrites || RefusesWrites || WritesLeft == 0 || next.Total > Capacity)
            {
                if (ChangesWhenRefusing) Contents = next;
                return FluidWriteOutcome.Refused;
            }

            if (_port.MisreportWrites) return FluidWriteOutcome.Mismatch;
            Contents = next;
            WritesLeft--;
            return FluidWriteOutcome.Written;
        }
    }
}
