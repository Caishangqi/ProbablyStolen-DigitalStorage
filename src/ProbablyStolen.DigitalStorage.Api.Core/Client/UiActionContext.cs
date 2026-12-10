using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Api.Client;

/// <summary>A read-only snapshot of the terminal state exposed to action contributors.</summary>
public sealed class UiActionContext
{
    /// <summary>Creates a snapshot of the shown view, top subpage, stack depth and current terminal modules.</summary>
    public UiActionContext(string viewId, string? screenId, int screenDepth, IEnumerable<string> installedModuleIds)
    {
        if (screenDepth < 0) throw new ArgumentOutOfRangeException(nameof(screenDepth));
        if (screenDepth == 0 ? screenId != null : string.IsNullOrWhiteSpace(screenId))
            throw new ArgumentException("A screen id is required exactly when a subpage is open.", nameof(screenId));
        ViewId = viewId ?? throw new ArgumentNullException(nameof(viewId));
        ScreenId = screenId;
        ScreenDepth = screenDepth;
        if (installedModuleIds == null) throw new ArgumentNullException(nameof(installedModuleIds));
        InstalledModuleIds = Array.AsReadOnly(installedModuleIds.ToArray());
    }

    /// <summary>Gets the current view id, including while a subpage covers the view.</summary>
    public string ViewId { get; }

    /// <summary>Gets the id of the top subpage, or null over the view.</summary>
    public string? ScreenId { get; }

    /// <summary>Gets the number of open subpages, or zero over the view.</summary>
    public int ScreenDepth { get; }

    /// <summary>Gets the native item identifiers of modules installed in this terminal.</summary>
    public IReadOnlyList<string> InstalledModuleIds { get; }
}
