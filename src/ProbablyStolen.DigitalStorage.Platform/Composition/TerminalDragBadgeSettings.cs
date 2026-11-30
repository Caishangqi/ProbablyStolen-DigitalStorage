using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Ui;
using ProbablyStolen.DigitalStorage.Platform.Localization;

namespace ProbablyStolen.DigitalStorage.Platform.Composition;

internal sealed class TerminalDragBadgeSettings
{
    private const string Prefix = "terminal_drag_badge_";
    private readonly ConfigEntry<int> _offsetX;
    private readonly ConfigEntry<int> _offsetY;
    private readonly ConfigEntry<int> _textSize;
    private readonly ConfigEntry<int> _pulse;
    private readonly ConfigEntry<string> _textColor;
    private readonly ConfigEntry<string> _backgroundColor;

    internal TerminalDragBadgeSettings(ModConfig config, ModText text, string section)
    {
        _offsetX = DefineNumber("offset_x", DragAmountBadgeStyle.DefaultOffsetX);
        _offsetY = DefineNumber("offset_y", DragAmountBadgeStyle.DefaultOffsetY);
        _textSize = DefineNumber("size_percent", DragAmountBadgeStyle.DefaultSizePercent);
        _pulse = DefineNumber("pulse_percent", DragAmountBadgeStyle.DefaultPulsePercent);
        _textColor = DefineColor("text_color", DragAmountBadgeStyle.DefaultTextColor);
        _backgroundColor = DefineColor("background_color", DragAmountBadgeStyle.DefaultBackgroundColor);

        ConfigEntry<int> DefineNumber(string name, int initial) => config.Define(Prefix + name, initial, section,
            () => text.Get(Prefix + name + "_name"), tooltip: () => text.Get(Prefix + name + "_desc"));
        ConfigEntry<string> DefineColor(string name, string initial) => config.Define(Prefix + name, initial, section,
            () => text.Get(Prefix + name + "_name"), tooltip: () => text.Get(Prefix + name + "_desc"));
    }

    internal IEnumerable<ConfigEntry> Entries => new ConfigEntry[]
        { _offsetX, _offsetY, _textSize, _pulse, _textColor, _backgroundColor };

    internal DragAmountBadgeStyle Read() => new(_offsetX.Value, _offsetY.Value, _textSize.Value, _pulse.Value,
        _textColor.Value, _backgroundColor.Value);
}
