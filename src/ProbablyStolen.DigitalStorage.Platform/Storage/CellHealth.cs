using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Localization;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>Session state of each cell, with schema compatibility separate from page audit faults.</summary>
internal sealed class CellHealth
{
    private static readonly Dictionary<GameItem, CellHealthState> States = new();
    private static readonly ConditionalWeakTable<GameItem, object> FailedRestores = new();
    private static readonly List<Func<GameItem, string?>> RecordAudits = new();
    private readonly CellDiagnostics _diagnostics;

    internal CellHealth(ModText text, CellDiagnostics diagnostics)
    {
        _ = text ?? throw new ArgumentNullException(nameof(text));
        _diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
    }

    internal void Detach() { }

    /// <summary>
    /// Adds a check a cell family runs on its own record after a load, once the pages match the layout. It returns
    /// why the cell fails, or null; a failing cell is protected as it is. Adding the same check again does nothing.
    /// </summary>
    internal static void AddRecordAudit(Func<GameItem, string?> audit)
    {
        if (audit == null) throw new ArgumentNullException(nameof(audit));
        if (!RecordAudits.Contains(audit)) RecordAudits.Add(audit);
    }

    internal static CellHealthState Get(GameItem? cell) =>
        cell == null ? CellHealthState.Available : ResolveSchema(cell) ?? SessionState(cell);

    private static CellHealthState SessionState(GameItem cell) =>
        States.TryGetValue(cell, out var state) ? state : CellHealthState.Available;

    internal static void RecordRestoreFailure(GameItem cell) => FailedRestores.GetValue(cell, _ => new object());

    private static CellHealthState? ResolveSchema(GameItem cell)
    {
        var gate = CellTags.Classify(cell);
        if (gate == SchemaGate.TooNew || gate == SchemaGate.Invalid)
            return CellHealthState.AfterLoad(gate, layoutValid: true, pagesComplete: true);
        if (FailedRestores.TryGetValue(cell, out _))
            return new CellHealthState(CellHealthStatus.Unavailable, CellUnavailableReason.RestoreFailed);
        if (gate == SchemaGate.Current) return null;
        var layoutValid = CellTags.TryReadLayout(cell, out _);
        return CellHealthState.AfterLoad(gate, layoutValid, layoutValid && CellPages.IsComplete(cell));
    }

    internal static void Set(GameItem cell, CellHealthState state, bool notify = true)
    {
        var previous = SessionState(cell);
        if (previous.Status == CellHealthStatus.Unavailable) return;
        if (state.Status == CellHealthStatus.Available) States.Remove(cell);
        else States[cell] = state;
        if (notify && (previous.Status != state.Status || previous.Reason != state.Reason)) CellPages.QueueInventoryChange(cell);
    }

    /// <summary>Checks every cell reachable from the store's inventories after a save loaded.</summary>
    internal void Run()
    {
        States.Clear();
        foreach (var item in StoredScans.Everything(EmporiumEntry.Instance))
        {
            if (CellPages.Tabs(item) == null) continue;
            if (!BasicCellHandler.Instance.IsAssemblyConsistent(item))
                _diagnostics.Once(item, LogVerbosity.Error, "cell_assembly_inconsistent",
                    "inconsistent cell assembly retained. Mounting and disassembly are unavailable.",
                    () => CellLogFields.For(item));
            var state = Assess(item, out var recordFailure);
            if (recordFailure != null)
                _diagnostics.Once(item, LogVerbosity.Error, "cell_record_audit_failed",
                    "A cell was kept as it is because its record does not check out.",
                    () => CellLogFields.For(item, LogField.Of("reason", recordFailure)));
            Set(item, state);
            if (state.Status is CellHealthStatus.Protected or CellHealthStatus.Unavailable)
            {
                var pageFault = state.Reason is CellUnavailableReason.InvalidLayout or CellUnavailableReason.RestoreFailed;
                var auditFault = state.Status == CellHealthStatus.Protected || pageFault;
                _diagnostics.Once(item, LogVerbosity.Error,
                    auditFault ? "cell_page_audit_failed" : "cell_schema_unavailable",
                    pageFault ? "The cell's pages could not be verified after decoding. Do not save this session."
                        : auditFault ? "Some cell roots were excluded because their pages cannot be verified."
                        : "Cell schema is not supported.",
                    () => CellLogFields.For(item, LogField.Of("reason", state.Reason.ToString())));
            }
        }

        if (CellPageRestore.TakeLastFailure() is { } error)
            _diagnostics.Write(LogVerbosity.Error, "cell_page_restore_failed", "Page restore failed.", error: error);
    }

    private static CellHealthState Assess(GameItem cell, out string? recordFailure)
    {
        recordFailure = null;
        if (ResolveSchema(cell) is { } restricted) return restricted;
        if (!CellTags.TryReadLayout(cell, out _))
            return new CellHealthState(CellHealthStatus.Protected, CellUnavailableReason.InvalidLayout);
        if (!CellPages.IsComplete(cell))
            return new CellHealthState(CellHealthStatus.Protected, CellUnavailableReason.RestoreFailed);
        foreach (var audit in RecordAudits)
            if ((recordFailure = audit(cell)) != null)
                return new CellHealthState(CellHealthStatus.Protected, CellUnavailableReason.RecordInvalid);
        try
        {
            _ = CellTypeLimitSource.ReadOrBase(cell).StorageTypeLimit;
        }
        catch (ArgumentException)
        {
            return new CellHealthState(CellHealthStatus.Unavailable, CellUnavailableReason.InvalidTypeLimit);
        }

        return CellHealthState.Available;
    }
}
