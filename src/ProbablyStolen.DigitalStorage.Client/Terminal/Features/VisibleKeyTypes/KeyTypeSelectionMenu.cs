using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.VisibleKeyTypes;

/// <summary>One switch of the visible types page.</summary>
public sealed class KeyTypeToggle
{
    internal KeyTypeToggle(KeyType type, bool on, bool canSwitch)
    {
        Type = type;
        On = on;
        CanSwitch = canSwitch;
    }

    /// <summary>Gets the type.</summary>
    public KeyType Type { get; }

    /// <summary>Gets the label key.</summary>
    public string LabelKey => KeyTypeSelectionButton.LabelKey(Type);

    /// <summary>Gets whether the type is shown.</summary>
    public bool On { get; }

    /// <summary>Gets whether the switch responds; the last shown type cannot be turned off.</summary>
    public bool CanSwitch { get; }
}

/// <summary>The content of the visible types page: a switch per allowed type and an optional status line.</summary>
public sealed class KeyTypeSelectionMenu
{
    /// <summary>The status line shown when fluids are allowed but the network has no fluid cell.</summary>
    public const string InstallFluidCellKey = "terminal_key_types_install_fluid_cell";

    private readonly KeyTypeSelection _selection;
    private readonly Func<bool> _hasFluidCells;

    /// <summary>Creates the page content.</summary>
    /// <param name="selection">The window's selection.</param>
    /// <param name="hasFluidCells">Reads whether the network has a fluid cell mounted.</param>
    public KeyTypeSelectionMenu(KeyTypeSelection selection, Func<bool> hasFluidCells)
    {
        _selection = selection ?? throw new ArgumentNullException(nameof(selection));
        _hasFluidCells = hasFluidCells ?? throw new ArgumentNullException(nameof(hasFluidCells));
    }

    /// <summary>Gets a switch per allowed type, in key type order.</summary>
    public IReadOnlyList<KeyTypeToggle> Toggles()
    {
        var states = _selection.Enabled();
        var shown = states.Count(state => state.Value);
        return states.Select(state => new KeyTypeToggle(state.Key, state.Value, !state.Value || shown > 1)).ToArray();
    }

    /// <summary>Flips a type's switch; the selection refuses to hide its last type.</summary>
    public void Toggle(KeyType type)
    {
        if (type == null) throw new ArgumentNullException(nameof(type));
        _selection.SetEnabled(type, !_selection.IsEnabled(type));
    }

    /// <summary>Gets the status line key, or null when there is nothing to say.</summary>
    public string? StatusKey() =>
        _selection.Enabled().ContainsKey(KeyType.Fluids()) && !_hasFluidCells() ? InstallFluidCellKey : null;
}
