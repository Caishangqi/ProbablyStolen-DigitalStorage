using System;
using ProbablyStolen.DigitalStorage.Common.Application.Queries;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

/// <summary>Names why a terminal's network shows no items, with the same text as the machine tooltips.</summary>
public static class TerminalOfflineReason
{
    /// <summary>Gets the text key for a network that is not online, or null when it is.</summary>
    public static string? KeyOf(GridStorageStatus status) => status switch
    {
        GridStorageStatus.Online => null,
        GridStorageStatus.NoController => "network_status_no_controller",
        GridStorageStatus.ControllerConflict => "network_status_controller_conflict",
        GridStorageStatus.Unpowered => "network_status_unpowered",
        GridStorageStatus.StorageUnavailable => "terminal_storage_unavailable",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported storage status.")
    };
}
