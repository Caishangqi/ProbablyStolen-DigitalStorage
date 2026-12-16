using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Localization;

namespace ProbablyStolen.DigitalStorage.Platform.Composition;

/// <summary>The switches of the fluid badge and panel on bucket cards; every part starts on.</summary>
internal sealed class FluidTooltipSettings
{
    private const string Prefix = "fluid_tooltip_";
    private readonly ConfigEntry<bool> _badge;
    private readonly ConfigEntry<bool> _panel;
    private readonly ConfigEntry<bool> _rules;
    private readonly ConfigEntry<bool> _warnings;
    private readonly ConfigEntry<bool> _place;
    private readonly ConfigEntry<bool> _capacity;

    internal FluidTooltipSettings(ModConfig config, ModText text, string section)
    {
        _badge = Define("badge");
        _panel = Define("panel");
        _rules = Define("rules");
        _warnings = Define("warnings");
        _place = Define("place");
        _capacity = Define("capacity");

        ConfigEntry<bool> Define(string name) => config.Define(Prefix + name, true, section,
            () => text.Get(Prefix + name + "_name"), tooltip: () => text.Get(Prefix + name + "_desc"));
    }

    internal IEnumerable<ConfigEntry> Entries => new ConfigEntry[] { _badge, _panel, _rules, _warnings, _place, _capacity };

    internal FluidTooltipOptions Read() =>
        new(_badge.Value, _panel.Value, _rules.Value, _warnings.Value, _place.Value, _capacity.Value);
}
