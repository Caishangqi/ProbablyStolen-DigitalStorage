using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;

/// <summary>
/// Warns on a slot that holds items merged by identifier because their state could not be read: taking one out may
/// give an item whose contents or features differ from another in the same slot.
/// </summary>
public sealed class UnverifiedEntryTooltip : ITooltipStage
{
    /// <summary>The contributor id.</summary>
    public const string ContributorId = "unverified_identity";

    /// <summary>The localization key of the warning.</summary>
    public const string TextKey = "terminal_tooltip_unverified";

    private readonly IItemIdentityDiagnostics _identities;

    /// <summary>Creates the contributor.</summary>
    /// <param name="identities">Tells which keys stand in for unreadable items.</param>
    public UnverifiedEntryTooltip(IItemIdentityDiagnostics identities) =>
        _identities = identities ?? throw new ArgumentNullException(nameof(identities));

    /// <inheritdoc />
    public int Order => 10;

    /// <inheritdoc />
    public bool IsActive(TerminalContext context) => true;

    /// <inheritdoc />
    public void Contribute(DisplayEntry entry, TerminalContext context, EntryAttributes attributes, EntryTooltipSink sink)
    {
        if (entry.Members.Any(member => member.Key is ItemKey item && _identities.FallbackOf(item)?.Merged == true))
            sink.Body(StorageTerminalFeature.ItemDetailsPanel.Id, TextKey);
    }

    // Every window shares this stage; a window letting it go leaves nothing to release.
    void IDisposable.Dispose()
    {
    }
}
