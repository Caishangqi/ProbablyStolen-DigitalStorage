using System;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal;

internal sealed class TerminalLoadOverlay
{
    private readonly Image _backdrop;
    private readonly RectTransform _fill;
    private readonly UiText _phase;
    private readonly ModText _text;
    private TerminalLoadProgress? _lastProgress;

    internal TerminalLoadOverlay(RectTransform content, ModText text)
    {
        _text = text;
        _backdrop = AddImage(content, "terminal_load", new Color32(35, 32, 45, 255), raycast: true);
        NativeWindowLayer.AttachInputShield(_backdrop.rectTransform, "terminal_load_native_shield");
        NativeWindowLayer.BlockWindowDrag(_backdrop.gameObject);
        _backdrop.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        Bounds(_backdrop.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        var track = AddImage(_backdrop.rectTransform, "track", new Color32(67, 65, 76, 255));
        Bounds(track.rectTransform, new Vector2(0.18f, 0.5f), new Vector2(0.82f, 0.5f),
            new Vector2(0f, 8f), new Vector2(0f, 16f));
        _fill = AddImage(track.rectTransform, "fill", new Color32(163, 196, 178, 255)).rectTransform;
        Bounds(_fill, Vector2.zero, new Vector2(0f, 1f), Vector2.zero, Vector2.zero);
        var phase = new UiComponentFactory().CreateText(_backdrop.rectTransform, string.Empty, "terminal_load_phase");
        if (phase.Value == null) throw new InvalidOperationException(phase.Error!.Message);
        _phase = phase.Value;
        Bounds((RectTransform)_phase.Root.transform, new Vector2(0.08f, 0.5f), new Vector2(0.92f, 0.5f),
            new Vector2(0f, -26f), new Vector2(0f, 4f));
        _phase.Text.alignment = TextAlignmentOptions.Center;
    }

    internal void Show(TerminalLoadProgress progress = default)
    {
        _lastProgress = null;
        _backdrop.gameObject.SetActive(true);
        Present(progress);
    }

    internal void Present(TerminalLoadProgress progress)
    {
        if (_lastProgress is { } previous && previous.Stage == progress.Stage &&
            previous.Completed == progress.Completed && previous.Total == progress.Total) return;
        _lastProgress = progress;
        var key = progress.Stage switch
        {
            TerminalLoadStage.Slots => "terminal_load_slots",
            TerminalLoadStage.Cells => "terminal_load_cells",
            TerminalLoadStage.Entries => "terminal_load_entries",
            TerminalLoadStage.Keys => "terminal_load_keys",
            TerminalLoadStage.Layout => "terminal_load_layout",
            TerminalLoadStage.Icons => "terminal_load_icons",
            TerminalLoadStage.Validate => "terminal_load_validate",
            _ => "terminal_load_connect"
        };
        _fill.anchorMax = new Vector2(progress.Total > 0 ? (float)progress.Completed / progress.Total : 0f, 1f);
        var phase = _text.Get(key);
        _phase.Text.text = progress.Total > 0 ? _text.Get("terminal_load_count", phase, progress.Completed, progress.Total) : phase;
    }

    internal void Failed(string key = "terminal_load_failed")
    {
        _fill.anchorMax = new Vector2(0f, 1f);
        _phase.Text.text = _text.Get(key);
    }

    internal bool Covers(Vector2 point, Camera? camera) =>
        _backdrop.isActiveAndEnabled && RectTransformUtility.RectangleContainsScreenPoint(_backdrop.rectTransform, point, camera);

    internal void BringToFront() => _backdrop.rectTransform.SetAsLastSibling();

    internal void Hide() => _backdrop.gameObject.SetActive(false);

    private static Image AddImage(Transform parent, string name, Color32 color, bool raycast = false)
    {
        var image = UiComponentFactory.CreateImage(name).Image;
        image.transform.SetParent(parent, false);
        image.color = color;
        image.raycastTarget = raycast;
        return image;
    }

    private static void Bounds(RectTransform rect, Vector2 min, Vector2 max, Vector2 insetMin, Vector2 insetMax)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = insetMin;
        rect.offsetMax = insetMax;
    }
}
