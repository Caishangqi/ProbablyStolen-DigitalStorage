using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

/// <summary>One online/offline storage snapshot for the terminal view.</summary>
public sealed class TerminalInventorySnapshot
{
    /// <summary>Creates an immutable terminal snapshot.</summary>
    /// <param name="online">Whether the network is available.</param>
    /// <param name="entries">The display entries.</param>
    /// <param name="storageUnavailable">Whether mounted content failed validation.</param>
    /// <param name="offlineReason">The text key saying why an offline network is offline.</param>
    public TerminalInventorySnapshot(bool online, IEnumerable<TerminalEntry> entries,
        bool storageUnavailable = false, string? offlineReason = null)
    {
        if (entries == null)
        {
            throw new ArgumentNullException(nameof(entries));
        }

        Online = online;
        StorageUnavailable = storageUnavailable;
        OfflineReason = online ? null : offlineReason;
        Entries = entries.Where(entry => entry != null).ToArray();
    }

    /// <summary>Gets whether the network is available.</summary>
    public bool Online { get; }

    /// <summary>Gets whether mounted content failed validation instead of being empty.</summary>
    public bool StorageUnavailable { get; }

    /// <summary>Gets the text key saying why the network is offline, or null when online or unknown.</summary>
    public string? OfflineReason { get; }

    /// <summary>Gets the immutable display entries.</summary>
    public IReadOnlyList<TerminalEntry> Entries { get; }
}
