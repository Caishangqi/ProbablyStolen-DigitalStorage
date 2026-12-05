using ProbablyStolen.DigitalStorage.Api.Client;
using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

/// <summary>What a slot grid page does when one of its right dock buttons is pressed.</summary>
public interface ISlotDockActions
{
    /// <summary>Gets how many slots the page has selected.</summary>
    int SelectedCount(TerminalContext context);

    /// <summary>Opens the configuration of the only selected slot.</summary>
    void Configure(TerminalContext context);

    /// <summary>Deletes every selected slot.</summary>
    void Delete(TerminalContext context);

    /// <summary>Copies the only selected slot to the nearest free slot.</summary>
    void Duplicate(TerminalContext context);

    /// <summary>Clears the link of every selected slot; called only when the page offers links.</summary>
    void ClearLink(TerminalContext context);
}

/// <summary>
/// Registers the right dock buttons that mirror the slot shortcuts: one selected slot shows configure, delete and copy
/// (and clear link where offered); several selected slots show only the buttons that act on all of them.
/// </summary>
public static class SlotDockActions
{
    /// <summary>The configure button icon.</summary>
    public const string ConfigureIcon = "button_edit";

    /// <summary>The delete button icon.</summary>
    public const string DeleteIcon = "button_delete";

    /// <summary>The copy button icon.</summary>
    public const string CopyIcon = "button_copy";

    /// <summary>The clear link button icon.</summary>
    public const string ClearLinkIcon = "button_bus_unlink";

    /// <summary>Registers the buttons under ids starting with <paramref name="idPrefix"/>.</summary>
    /// <param name="registry">The registry; the right dock must be registered by freeze.</param>
    /// <param name="idPrefix">The prefix of the four button ids.</param>
    /// <param name="scope">The view or screen the buttons belong to.</param>
    /// <param name="actions">The page's slot actions.</param>
    /// <param name="offersClearLink">Whether the page has links to clear.</param>
    public static void Register(TerminalRegistry registry, string idPrefix, TerminalActionScope scope, ISlotDockActions actions,
        bool offersClearLink)
    {
        if (registry == null) throw new ArgumentNullException(nameof(registry));
        if (string.IsNullOrEmpty(idPrefix)) throw new ArgumentException("A prefix is required.", nameof(idPrefix));
        if (scope == null) throw new ArgumentNullException(nameof(scope));
        if (actions == null) throw new ArgumentNullException(nameof(actions));

        bool Single(TerminalContext context) => actions.SelectedCount(context) == 1;
        bool Any(TerminalContext context) => actions.SelectedCount(context) > 0;
        ButtonAppearance ForCount(TerminalContext context, string icon, string single, string many) =>
            new(icon, actions.SelectedCount(context) > 1 ? many : single);

        var configure = new ButtonAppearance(ConfigureIcon, "slot_quick_configure_tip");
        var copy = new ButtonAppearance(CopyIcon, "slot_quick_copy_tip");
        registry.AddAction(new TerminalAction(idPrefix + ".configure", 0, TerminalActionPlacement.Rail(TerminalRailSide.Right), scope,
            Single, _ => configure, actions.Configure));
        if (offersClearLink)
            registry.AddAction(new TerminalAction(idPrefix + ".clear_link", 10, TerminalActionPlacement.Rail(TerminalRailSide.Right), scope,
                Any, context => ForCount(context, ClearLinkIcon, "slot_quick_unlink_tip", "slot_quick_unlink_many_tip"),
                actions.ClearLink));
        registry.AddAction(new TerminalAction(idPrefix + ".delete", 20, TerminalActionPlacement.Rail(TerminalRailSide.Right), scope,
            Any, context => ForCount(context, DeleteIcon, "slot_quick_delete_tip", "slot_quick_delete_many_tip"),
            actions.Delete));
        registry.AddAction(new TerminalAction(idPrefix + ".copy", 30, TerminalActionPlacement.Rail(TerminalRailSide.Right), scope,
            Single, _ => copy, actions.Duplicate));
    }
}
