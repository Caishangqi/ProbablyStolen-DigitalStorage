using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Tooltips;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Rules;

/// <summary>The picture and name row of a rule page.</summary>
internal sealed class RuleHeader
{
    private readonly UiInput _name;
    private readonly Action<ItemPicture?> _showPicture;

    internal RuleHeader(Image highlight, UiInput name, Action<ItemPicture?> showPicture) =>
        (Highlight, _name, _showPicture) = (highlight, name, showPicture);

    /// <summary>Gets the hidden border around the picture that pages taking samples show while one is dragged.</summary>
    internal Image Highlight { get; }

    /// <summary>Shows the stored name unless the player is typing one.</summary>
    internal void ShowName(string? name)
    {
        if (!_name.Input.isFocused) _name.Input.SetTextWithoutNotify(name ?? string.Empty);
    }

    internal void ShowPicture(ItemPicture? picture) => _showPicture(picture);
}

/// <summary>The parts item and fluid rule pages share: the picture and name row, and the sample attribute table.</summary>
internal static class RulePageParts
{
    // The picture keeps the original slot size; only the overview grid follows the slot size setting.
    private const float PicturePixels = UiMetricsSnapshot.BaseSlotPixels;
    private const float HeaderGap = 6f;
    private const int SampleRowsBeforeScroll = 5;
    private const float SampleRowHeight = 22f;
    private const float SampleGap = 2f;

    /// <summary>Adds the rule's picture and name input, together <paramref name="width"/> wide.</summary>
    internal static RuleHeader BuildHeader(UiComposition builder, ItemPictureCapture pictures, ItemPicture? picture, string placeholder,
        string? name, float width, Action<string> rename)
    {
        builder.BeginRow(HeaderGap, TextAnchor.MiddleLeft);
        var (highlight, showPicture) = AddPicture(builder.CurrentContainer, pictures);
        showPicture(picture);
        var input = builder.AddInput(placeholder, name ?? string.Empty, rename);
        RuleCardWidgets.SetSize(input, width - HeaderGap - PicturePixels, RuleCardWidgets.ControlHeight);
        InputEllipsis.Attach(input);
        builder.End();
        return new RuleHeader(highlight, input, showPicture);
    }

    /// <summary>
    /// Lists a sample's attributes; the table scrolls beyond a few rows.
    /// </summary>
    internal static void BuildSampleTable(UiComposition builder, float bodyWidth, IReadOnlyList<(string Name, string Value)> rows,
        string unknown)
    {
        MachinerySection.BeginIntake(builder, bodyWidth, SampleGap);
        var width = MachinerySection.IntakeInner(bodyWidth);
        if (rows.Count > SampleRowsBeforeScroll)
        {
            var view = builder.BeginScroll(SampleRowsBeforeScroll * (SampleRowHeight + SampleGap) - SampleGap);
            width = RuleCardWidgets.ConfigureListScroll(view, width, SampleGap);
        }
        else builder.BeginColumn(SampleGap);

        var nameWidth = Mathf.Floor((width - 24f) * 0.56f);
        for (var index = 0; index < rows.Count; index++)
        {
            var (name, value) = rows[index];
            builder.BeginRow(8f, TextAnchor.MiddleLeft);
            var row = builder.CurrentContainer.gameObject;
            RuleCardWidgets.FixWidth(row, width);
            var height = row.GetComponent<LayoutElement>();
            height.minHeight = height.preferredHeight = SampleRowHeight;
            height.flexibleHeight = 0f;
            if (index % 2 == 1) RuleCardWidgets.Fill(row, RuleCardWidgets.StripeFill);
            if (builder.CurrentContainer.GetComponent<HorizontalLayoutGroup>() is { } line)
                line.padding = new RectOffset(8, 8, 2, 2);
            AddCell(builder, name, nameWidth);
            var valueLabel = AddCell(builder, value.Length == 0 ? unknown : value, width - nameWidth - 24f);
            valueLabel.Text.color = value.Length == 0 ? MachineryStyle.BUTTON_TEXT_DISABLED : MachineryStyle.VALUE_TEXT;
            builder.End();
        }

        builder.End();
        builder.End();
    }

    private static UiText AddCell(UiComposition builder, string text, float width)
    {
        var shown = TooltipLiteralText.ForRichText(text);
        var label = builder.AddLabel(shown);
        RuleCardWidgets.FixWidth(label.Root, width);
        RuleCardWidgets.Ellipsis(label);
        TerminalTooltipPresenter.SetText(label, shown);
        return label;
    }

    private static (Image Highlight, Action<ItemPicture?> Show) AddPicture(Transform parent, ItemPictureCapture pictures)
    {
        var slot = UiComponentFactory.CreateImage("partition_rule_picture").Image;
        slot.transform.SetParent(parent, false);
        slot.sprite = MachineryStyle.Cell;
        slot.type = Image.Type.Sliced;
        slot.pixelsPerUnitMultiplier = 0.5f;
        slot.raycastTarget = false;
        var layout = slot.gameObject.AddComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = layout.minHeight = layout.preferredHeight = PicturePixels;
        var icon = UiComponentFactory.CreateImage("partition_rule_icon").Image;
        icon.transform.SetParent(slot.transform, false);
        icon.preserveAspect = true;
        icon.raycastTarget = false;
        Stretch(icon.rectTransform);
        var view = UiComponentFactory.CreateRect("partition_rule_view");
        view.SetParent(slot.transform, false);
        Stretch(view);
        var layers = new List<Image>();

        var highlight = UiComponentFactory.CreateImage("partition_rule_drop").Image;
        highlight.transform.SetParent(slot.transform, false);
        var rect = highlight.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(-2f, -2f);
        rect.offsetMax = new Vector2(2f, 2f);
        highlight.type = Image.Type.Sliced;
        highlight.raycastTarget = false;
        highlight.enabled = false;
        return (highlight, picture => pictures.Show(view, layers, icon, picture, true));
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(4f, 4f);
        rect.offsetMax = new Vector2(-4f, -4f);
    }
}
