using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>Which way liquid moves between a player container and the network.</summary>
public enum FluidTransferKind
{
    /// <summary>From the container into a bucket.</summary>
    Deposit = 0,

    /// <summary>From a bucket into the container.</summary>
    Fill = 1
}

/// <summary>One bucket in a network: the cell's session token and the rule slot.</summary>
public readonly struct FluidBucketTarget : IEquatable<FluidBucketTarget>
{
    /// <summary>Creates a target.</summary>
    public FluidBucketTarget(int cellToken, FluidSlotRef slot)
    {
        CellToken = cellToken;
        Slot = slot;
    }

    /// <summary>Gets the token the platform gave the cell for this session.</summary>
    public int CellToken { get; }

    /// <summary>Gets the rule slot.</summary>
    public FluidSlotRef Slot { get; }

    /// <inheritdoc />
    public bool Equals(FluidBucketTarget other) => CellToken == other.CellToken && Slot == other.Slot;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is FluidBucketTarget other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => unchecked(CellToken * 397 ^ Slot.GetHashCode());

    /// <inheritdoc />
    public override string ToString() => $"cell {CellToken} {Slot}";
}

/// <summary>A deposit or fill request; the id is unique in the session and runs at most once.</summary>
public sealed class FluidTransferRequest
{
    /// <summary>Creates a request.</summary>
    /// <exception cref="ArgumentException">A fill has no target bucket.</exception>
    public FluidTransferRequest(long requestId, FluidTransferKind kind, FluidBucketTarget? target, long requestedAmount,
        FluidPreviewStamp? stamp = null)
    {
        if (kind == FluidTransferKind.Fill && target == null)
            throw new ArgumentException("A fill names the bucket it takes from.", nameof(target));
        RequestId = requestId;
        Kind = kind;
        Target = target;
        RequestedAmount = requestedAmount > 0
            ? requestedAmount
            : throw new ArgumentOutOfRangeException(nameof(requestedAmount), requestedAmount, "Move at least one microlitre.");
        Stamp = stamp;
    }

    /// <summary>Gets the request id.</summary>
    public long RequestId { get; }

    /// <summary>Gets the direction.</summary>
    public FluidTransferKind Kind { get; }

    /// <summary>Gets the bucket; null lets a deposit choose one.</summary>
    public FluidBucketTarget? Target { get; }

    /// <summary>Gets the most microlitres to move.</summary>
    public long RequestedAmount { get; }

    /// <summary>Gets the preview the player confirmed; a different state asks for a new preview.</summary>
    public FluidPreviewStamp? Stamp { get; }
}

/// <summary>A fluid cell mounted in the network, with the token requests use to name it.</summary>
public sealed class FluidCellMount
{
    /// <summary>Creates a mount.</summary>
    public FluidCellMount(int cellToken, IFluidStorage storage, int priority)
    {
        CellToken = cellToken;
        Storage = storage ?? throw new ArgumentNullException(nameof(storage));
        Priority = priority;
    }

    /// <summary>Gets the cell token.</summary>
    public int CellToken { get; }

    /// <summary>Gets the cell's storage.</summary>
    public IFluidStorage Storage { get; }

    /// <summary>Gets the drive priority.</summary>
    public int Priority { get; }
}

/// <summary>What the platform read again on the game thread for one request.</summary>
public sealed class FluidTransferScene
{
    /// <summary>Creates a scene.</summary>
    public FluidTransferScene(bool online, IFluidEndpoint? container, IReadOnlyList<FluidCellMount> cells, IFluidCellGuard guard)
    {
        Online = online;
        Container = container;
        Cells = cells ?? throw new ArgumentNullException(nameof(cells));
        Guard = guard ?? throw new ArgumentNullException(nameof(guard));
    }

    /// <summary>Gets whether the network has a controller and power.</summary>
    public bool Online { get; }

    /// <summary>Gets the player's container; null when it is gone, not the player's, or not supported.</summary>
    public IFluidEndpoint? Container { get; }

    /// <summary>Gets the healthy fluid cells of the network, in mount order.</summary>
    public IReadOnlyList<FluidCellMount> Cells { get; }

    /// <summary>Gets the guard that protects cells whose state could not be confirmed.</summary>
    public IFluidCellGuard Guard { get; }

    internal Action<int>? BeginCellMutation { get; set; }
}
