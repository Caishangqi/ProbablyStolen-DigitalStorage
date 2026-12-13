using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;

/// <summary>
/// The shown key types of the window. The selection lives in the window; this view reads it when a load starts and
/// when the window reports a change. Shown types share one grid.
/// </summary>
internal sealed partial class StorageTerminalView
{
    private static readonly IReadOnlyList<KeyType> ItemsOnly = new[] { KeyType.Items() };
    private Image? _cardStroke;

    private IReadOnlyList<KeyType> ShownKeyTypes() =>
        _host is IKeyTypeSelectionHost host ? host.GetKeyTypeSelection().EnabledSet() : ItemsOnly;

    // A copied set, so the background layout reads a value that a later change of the selection cannot touch.
    private static Predicate<KeyType> ShownPredicate(IReadOnlyList<KeyType> types) => new HashSet<KeyType>(types).Contains;

    private void ApplyKeyTypes()
    {
        CancelDrag();
        _menu.SetKeyTypes(ShownPredicate(ShownKeyTypes()));
        ApplyMenuView(preserveView: false);
    }

    private void StrokeCard(int index) => _grid.ShowSlotStroke(_cardStroke, index);
}
