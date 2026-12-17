using System;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.Common.Application.Storage;

/// <summary>
/// Stores roots in one cell's strip pages. It plans with <see cref="CellStorePlanner"/>, appends a page when the
/// plan needs one, moves the root through the port, and updates the view only after a verified move.
/// </summary>
public sealed class CellRootSink : IRootSink
{
    private readonly CellView _view;
    private readonly ICellPagesPort _pages;

    /// <summary>Creates a sink for inserting roots.</summary>
    public CellRootSink(CellView view, ICellPagesPort pages)
    {
        _view = view ?? throw new ArgumentNullException(nameof(view));
        _pages = pages ?? throw new ArgumentNullException(nameof(pages));
    }

    /// <inheritdoc />
    public TransferStep Accept(RootSnapshot root, Actionable mode, IActionSource source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        var partitionMark = TransferProfile.Mark();
        var refused = _view.Partition.Rejection(root.Key);
        TransferProfile.Add(TransferPart.PartitionCheck, partitionMark);
        if (refused is { } reason) return TransferStep.Rejected(reason);

        var planMark = TransferProfile.Mark();
        var plan = CellStorePlanner.Plan(_view, root.ToCandidate());
        TransferProfile.Add(TransferPart.StorePlan, planMark);
        if (plan.Rejection is { } rejection) return TransferStep.Rejected(rejection);
        if (mode == Actionable.Simulate) return TransferStep.Moved;

        if (plan.NewPage is { } geometry)
        {
            if (!_pages.TryAppendStripPage(geometry)) return TransferStep.Rejected(StoreRejection.PhysicalLimit);
            if (_view.AppendPage(geometry) != plan.Page)
                throw new InvalidOperationException("The appended page is not the planned page.");
        }

        var step = _pages.MoveInto(root, plan.Page, plan.Slot, out var stored);
        if (!step.IsMoved) return step;

        var recordMark = TransferProfile.Mark();
        _view.RecordStored(plan.Page, plan.Slot, stored, root.Units, root.Size);
        TransferProfile.Add(TransferPart.ViewRecord, recordMark);
        return step;
    }
}
