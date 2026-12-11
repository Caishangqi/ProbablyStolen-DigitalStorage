using System.Globalization;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using TMPro;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Storage host priority controls and their live value.</summary>
internal sealed class PriorityPanel
{
    internal const string Role = "priority";
    private const int ButtonWidth = 36;
    private const int ControlHeight = 16;
    private const int Gap = 4;
    private static readonly int[] Steps = { 1, 10, 100, 1000 };
    private static readonly ConditionalWeakTable<GameItem, PriorityPanel> Panels = new();
    private readonly GameItem _owner;
    private readonly IPriorityHost _host;
    private readonly EmptyPixelElement _fieldHost = new(RowWidth, ControlHeight);
    private TMP_InputField? _field;

    private PriorityPanel(GameItem owner, IPriorityHost host, ModText text)
    {
        _owner = owner;
        _host = host;
        var content = NativeControlFactory.Column(Row(1), _fieldHost, Row(-1),
            Note(text.Get("priority_insert_rule")), Note(text.Get("priority_extract_rule")));
        Panel = MachineHelper.Panel(text.Get("priority_title"), content, Role).SetHidden(true);
    }

    internal MachineryPanel Panel { get; }

    private static int RowWidth => Steps.Length * ButtonWidth + (Steps.Length - 1) * Gap;

    /// <summary>Creates the panel of a machine window and remembers it for the machine's priority page.</summary>
    /// <param name="owner">The machine whose native window shows the panel.</param>
    /// <param name="host">Reads and stores the machine's priority.</param>
    /// <param name="text">The localized texts.</param>
    internal static PriorityPanel Create(GameItem owner, IPriorityHost host, ModText text)
    {
        if (owner == null) throw new System.ArgumentNullException(nameof(owner));
        if (host == null) throw new System.ArgumentNullException(nameof(host));
        var panel = new PriorityPanel(owner, host, text);
        Panels.AddOrUpdate(owner, panel);
        return panel;
    }

    /// <summary>Gets the panel of a machine, or null for a machine created without one.</summary>
    internal static PriorityPanel? Of(GameItem owner) => Panels.TryGetValue(owner, out var panel) ? panel : null;

    /// <summary>Creates the value field on first use and shows the current priority.</summary>
    internal void Refresh()
    {
        if (_field == null && CustomUIManager.Instance != null) CreateField();
        ShowCurrent();
    }

    private void CreateField()
    {
        _fieldHost.rectTransform.sizeDelta = new Vector2(RowWidth, ControlHeight);
        var input = new UiComponentFactory().CreateInput(_fieldHost.handler.transform, string.Empty, string.Empty,
            name: "digital_storage_priority_input").Require();
        var rect = input.Rect;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        _field = input.Input;
        _field.pointSize = 7;
        if (_field.placeholder is TMP_Text placeholder) placeholder.text = string.Empty;
        if (_field.textComponent != null)
        {
            _field.textComponent.alignment = TextAlignmentOptions.Center;
            _field.textComponent.enableAutoSizing = false;
        }

        if (_field.textViewport != null)
        {
            _field.textViewport.anchorMin = Vector2.zero;
            _field.textViewport.anchorMax = Vector2.one;
            _field.textViewport.offsetMin = new Vector2(2, 1);
            _field.textViewport.offsetMax = new Vector2(-2, -1);
        }

        _field.onEndEdit.AddListener(Typed);
    }

    private MachineryStack Row(int sign)
    {
        var buttons = new PixelElement[Steps.Length];
        for (var index = 0; index < Steps.Length; index++)
        {
            var delta = sign * Steps[index];
            buttons[index] = NativeControlFactory.Button(delta.ToString("+0;-0", CultureInfo.InvariantCulture), () => Step(delta),
                ButtonWidth, ControlHeight).SetFillWidth(false);
        }

        return NativeControlFactory.Row(buttons);
    }

    private static MachineryText Note(string text) =>
        NativeControlFactory.Text(text, alignment: HorizontalAlignmentOptions.Left).SetFillWidth(true);

    internal void Detach()
    {
        if (_field != null) _field.onEndEdit.RemoveListener(Typed);
    }

    private void Step(int delta)
    {
        if (!CanEdit()) return;
        Store(PriorityBounds.Clamp((long)_host.GetPriority() + delta));
    }

    private void Typed(string text)
    {
        if (!CanEdit()) return;
        if (PriorityBounds.TryParse(text, out var priority)) Store(priority);
        else ShowCurrent();
    }

    private bool CanEdit() => _owner.contentWindow is MachinePixelWindow window && window.CanUse(_owner);

    // Writes only a changed value, so stepping past a bound or retyping the same number leaves the tag untouched.
    private void Store(int priority)
    {
        if (priority != _host.GetPriority()) _host.SetPriority(priority);
        ShowCurrent();
    }

    private void ShowCurrent() =>
        _field?.SetTextWithoutNotify(_host.GetPriority().ToString(CultureInfo.InvariantCulture));
}
