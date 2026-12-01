using System;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Applies the shared artwork and controls from the game's multipage handbook panel.</summary>
internal sealed class ManualPaperStyle
{
    private const string SectionArt = "notebook_manual_section";
    private readonly ButtonIcons _icons;

    internal ManualPaperStyle(ButtonIcons icons) => _icons = icons;

    internal void Apply(PaperUI paper)
    {
        var native = MultiPageUIManager.Instance;
        var panel = native != null ? native.panel : null;
        if (panel != null)
        {
            var original = panel.GetComponent<Image>();
            if (original != null && original.sprite != null && paper.Root.GetComponent<Image>() is { } background)
            {
                background.sprite = original.sprite;
                background.color = original.color;
                background.preserveAspect = original.preserveAspect;
            }

            ApplyButton(paper, "close", panel.transform.Find("CloseButton")?.GetComponent<Button>());
            ApplyButton(paper, "zoom", panel.transform.Find("WindowButton")?.GetComponent<Button>());
            ApplyButton(paper, "flip_left", native!.buttonLeft?.GetComponent<Button>());
            ApplyButton(paper, "flip_right", native.buttonRight?.GetComponent<Button>());
            ApplyPageNumber(paper, native.pageNumberText);
        }

        // The farm book retains the section image even when the paper catalog cannot resolve it.
        var section = panel?.transform.Find("BookFarm")?.GetComponentsInChildren<Image>(true)
            .FirstOrDefault(image => image.sprite != null && image.sprite.name == SectionArt);
        foreach (var element in paper.Data.AllElements())
        {
            if (element == null || string.IsNullOrEmpty(element.id) || !paper.Has(element.id)) continue;
            if (string.Equals(element.sprite, SectionArt, StringComparison.Ordinal))
            {
                if (section != null) SetImage(paper, element.id, section.sprite, section.color);
                continue;
            }
            if (!element.IsImage || !string.IsNullOrEmpty(element.sprite) ||
                !element.id.StartsWith("button_", StringComparison.Ordinal)) continue;
            var separator = element.id.IndexOf('@');
            if (separator > 0 && separator + 1 < element.id.Length)
                SetImage(paper, element.id, _icons.Overlay(element.id.Substring(0, separator)));
        }
    }

    private static void ApplyButton(PaperUI paper, string id, Button? original)
    {
        if (original == null || original.targetGraphic is not Image source || source.sprite == null || !paper.Has(id)) return;
        var target = paper.Get(id);
        if (target.image == null || target.button == null) return;
        target.image.sprite = source.sprite;
        target.image.color = source.color;
        target.image.type = source.type;
        target.image.preserveAspect = source.preserveAspect;
        target.button.spriteState = original.spriteState;
        target.button.colors = original.colors;
        target.button.transition = original.transition;
    }

    private static void ApplyPageNumber(PaperUI paper, TextMeshProUGUI? original)
    {
        if (original == null || !paper.Has("page_indicator") || paper.Get("page_indicator").text is not { } number) return;
        // The native page indicator supplies the font; the PaperUI localizer would reset it on each reopen.
        if (number.GetComponent<TMPLocalizer>() is { } localizer) localizer.enabled = false;
        number.font = original.font;
        number.fontStyle = original.fontStyle;
        number.color = original.color;
        // PaperUI scales the design canvas to twice its size. Native TMP values are in displayed pixels.
        number.fontSize = original.fontSize / paper.DisplayScale;
        number.fontSizeMin = original.fontSizeMin / paper.DisplayScale;
        number.fontSizeMax = original.fontSizeMax / paper.DisplayScale;
        number.enableAutoSizing = original.enableAutoSizing;
    }

    private static void SetImage(PaperUI paper, string id, Sprite? sprite, Color? tint = null)
    {
        if (sprite == null || paper.Get(id).image is not { } image) return;
        image.sprite = sprite;
        image.color = tint ?? Color.white;
    }
}
