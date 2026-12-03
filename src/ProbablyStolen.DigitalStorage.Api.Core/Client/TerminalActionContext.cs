using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Api.Client;

/// <summary>A read-only snapshot of the terminal state exposed to action contributors.</summary>
public sealed class TerminalActionContext
{
    /// <summary>Creates a snapshot of the shown view, top subpage and current terminal modules.</summary>
    public TerminalActionContext(string viewId, string? screenId, IEnumerable<string> installedModuleIds)
    {
        ViewId = viewId ?? throw new ArgumentNullException(nameof(viewId));
        ScreenId = screenId;
        if (installedModuleIds == null) throw new ArgumentNullException(nameof(installedModuleIds));
        InstalledModuleIds = Array.AsReadOnly(installedModuleIds.ToArray());
    }

    /// <summary>Gets the current view id, including while a subpage covers the view.</summary>
    public string ViewId { get; }

    /// <summary>Gets the id of the top subpage, or null over the view.</summary>
    public string? ScreenId { get; }

    /// <summary>Gets the native item identifiers of modules installed in this terminal.</summary>
    public IReadOnlyList<string> InstalledModuleIds { get; }
}
