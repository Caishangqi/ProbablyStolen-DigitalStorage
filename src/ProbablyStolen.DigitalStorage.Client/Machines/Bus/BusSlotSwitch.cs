using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Client.Machines.Bus;

/// <summary>
/// The switch of one or more slots. Pressing it turns slots off while any of them is on, because a slot stopped by
/// mistake only waits, while one started by mistake moves things.
/// </summary>
public readonly struct BusSlotSwitch
{
    /// <summary>The button icon while any slot is on.</summary>
    public const string OnIcon = "button_bus_slot_on";

    /// <summary>The button icon while every slot is off.</summary>
    public const string OffIcon = "button_bus_slot_off";

    private BusSlotSwitch(int count, int enabled) => (Count, EnabledCount) = (count, enabled);

    /// <summary>Gets how many slots the switch acts on.</summary>
    public int Count { get; }

    /// <summary>Gets how many of them are on.</summary>
    public int EnabledCount { get; }

    /// <summary>Gets whether pressing the switch turns the slots on.</summary>
    public bool TurnsOn => EnabledCount == 0;

    /// <summary>Gets the icon of the current state and a tooltip that also says what a press does.</summary>
    public UiActionAppearance Appearance => new(TurnsOn ? OffIcon : OnIcon, "bus_switch_button",
        TurnsOn ? "bus_switch_off" : EnabledCount == Count ? "bus_switch_on" : "bus_switch_mixed",
        new[] { (TurnsOn ? "bus_switch_turn_on" : "bus_switch_turn_off") + (Count > 1 ? "_many" : string.Empty) });

    /// <summary>Reads the switch of the given slots, or null when there are none.</summary>
    public static BusSlotSwitch? Of(IEnumerable<BusSlotConfig> slots)
    {
        var states = (slots ?? throw new ArgumentNullException(nameof(slots))).Select(slot => slot.Enabled).ToArray();
        return states.Length == 0 ? null : new BusSlotSwitch(states.Length, states.Count(enabled => enabled));
    }
}
