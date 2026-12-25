using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>
/// Tells a player editing one rule that its slot is off. Rule pages have no switch, because it would look like one for
/// the rule.
/// </summary>
internal static class BusSlotOffNote
{
    internal static void Add(UiComposition builder, IOBusWindow owner, float width)
    {
        if (owner.Draft.Editing is { Enabled: false }) FluidConditionPanel.Note(builder.AddWarning(owner.Text.Get("bus_slot_off_rule_note")), width);
    }
}
