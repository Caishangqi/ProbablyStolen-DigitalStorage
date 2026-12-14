using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

/// <summary>Buckets kept in memory, with switches that make the native side refuse or misreport.</summary>
internal sealed class MemoryFluidBucketPort : IFluidBucketPort
{
    private readonly Dictionary<int, MemoryBucket> _bound = new();

    internal int Spares { get; set; }

    internal int Allocated { get; private set; }

    internal int Released { get; private set; }

    internal bool RefuseAllocate { get; set; }

    internal bool RefuseGrow { get; set; }

    internal bool RefuseWrites { get; set; }

    internal bool MisreportWrites { get; set; }

    internal bool RefuseRelease { get; set; }

    internal MemoryBucket Fill(int slotId, FluidMixture contents, long capacity = FluidBucketCapacity.Initial)
    {
        var bucket = new MemoryBucket(this, capacity) { Contents = contents };
        _bound[slotId] = bucket;
        return bucket;
    }

    internal FluidMixture ContentsOf(int slotId) => _bound.TryGetValue(slotId, out var bucket) ? bucket.Contents : FluidMixture.Empty;

    internal bool IsBound(int slotId) => _bound.ContainsKey(slotId);

    internal long CapacityOf(int slotId) => _bound[slotId].Capacity;

    public bool TryOpen(FluidSlotRef slot, out IFluidEndpoint? endpoint)
    {
        endpoint = _bound.TryGetValue(slot.SlotId, out var bucket) ? bucket : null;
        return true;
    }

    public bool TryOpenSnapshot(out IReadOnlyDictionary<int, IFluidEndpoint> endpoints)
    {
        endpoints = _bound.ToDictionary(pair => pair.Key, pair => (IFluidEndpoint)pair.Value);
        return true;
    }

    public FluidPortOutcome BindSpare(FluidSlotRef slot)
    {
        if (Spares == 0) return FluidPortOutcome.NoSpare;
        Spares--;
        _bound[slot.SlotId] = new MemoryBucket(this, FluidBucketCapacity.Initial);
        return FluidPortOutcome.Done;
    }

    public FluidPortOutcome AllocateBucket(FluidSlotRef slot)
    {
        if (RefuseAllocate) return FluidPortOutcome.Refused;
        Allocated++;
        _bound[slot.SlotId] = new MemoryBucket(this, FluidBucketCapacity.Initial);
        return FluidPortOutcome.Done;
    }

    public FluidPortOutcome EnsureCapacity(FluidSlotRef slot, long capacityMicroliters)
    {
        if (RefuseGrow) return FluidPortOutcome.Refused;
        var bucket = _bound[slot.SlotId];
        if (bucket.Capacity < capacityMicroliters) bucket.Capacity = capacityMicroliters;
        return FluidPortOutcome.Done;
    }

    public FluidPortOutcome ReleaseBucket(FluidSlotRef slot)
    {
        if (RefuseRelease) return FluidPortOutcome.Refused;
        if (!_bound.Remove(slot.SlotId)) return FluidPortOutcome.Refused;
        Spares++;
        Released++;
        return FluidPortOutcome.Done;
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

        public FluidMixture Read() => Contents;

        public long GetCapacity() => Capacity;

        public FluidWriteOutcome Write(FluidMixture next)
        {
            if (_port.RefuseWrites || next.Total > Capacity) return FluidWriteOutcome.Refused;
            if (_port.MisreportWrites) return FluidWriteOutcome.Mismatch;
            Contents = next;
            return FluidWriteOutcome.Written;
        }
    }
}
