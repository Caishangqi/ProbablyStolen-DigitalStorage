using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>
/// Tells whether an import slot and an export slot on the same target of the same network may pass items back and
/// forth. The answer only decides a warning on the panel, so anything it cannot rule out counts as a possible loop.
/// </summary>
public static class BusLoopDetector
{
    /// <summary>Gets whether items the export slot sends may be taken straight back by the import slot.</summary>
    /// <param name="importFilter">The import slot's filter.</param>
    /// <param name="exportFilter">The export slot's filter.</param>
    /// <param name="exportSamples">The sample items of the export slot's item rules.</param>
    public static bool MayLoop(BusFilter importFilter, BusFilter exportFilter, IEnumerable<ItemKey> exportSamples)
    {
        if (importFilter == null) throw new ArgumentNullException(nameof(importFilter));
        if (exportFilter == null) throw new ArgumentNullException(nameof(exportFilter));
        if (exportSamples == null) throw new ArgumentNullException(nameof(exportSamples));
        if (exportFilter.IsEmpty) return false;
        if (importFilter.AdmitsEverything) return true;
        // A global rule can match items no sample shows, so it cannot be checked item by item.
        if (exportFilter.GlobalRules.Count > 0) return true;
        return exportSamples.Any(importFilter.Admits);
    }
}
