using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class UiComposition
{
    private readonly Stack<RectTransform> _containers = new();
    private readonly UiComponentFactory _factory;

    internal UiComposition(CustomUIWindow? window, RectTransform container)
    {
        _factory = new UiComponentFactory(window);
        _containers.Push(container != null ? container : throw new ArgumentNullException(nameof(container)));
    }

    internal RectTransform CurrentContainer => _containers.Peek();
    internal UiText AddLabel(string text) => _factory.CreateText(CurrentContainer, text).Require();
    internal UiText AddHeader(string text) => _factory.CreateHeader(CurrentContainer, text).Require();
    internal UiText AddWarning(string text) => _factory.CreateWarning(CurrentContainer, text).Require();
    internal UiButton AddCloseButton(Action onClick) => _factory.CreateCloseButton(CurrentContainer, onClick).Require();
    internal UiButton AddPointerButton(string text, Action onClick) => _factory.CreateButton(CurrentContainer, text, onClick).Require();

    internal UiInput AddInput(string placeholder, string initial = "", Action<string>? onChanged = null,
        Action<string>? onTyping = null) => _factory.CreateInput(CurrentContainer, placeholder, initial, onChanged, onTyping).Require();

    internal UiToggle AddToggle(string label, bool initial, Action<bool> onChanged) =>
        _factory.CreateToggle(CurrentContainer, label, initial, onChanged).Require();

    internal UiImage AddArtwork(Sprite? sprite, float width, float height)
    {
        var image = UiComponentFactory.CreateArtwork(CurrentContainer, sprite);
        image.SetPreferredSize(width, height);
        return image;
    }

    internal RectTransform BeginRow(float spacing = 4f, TextAnchor alignment = TextAnchor.UpperLeft) =>
        BeginGroup<HorizontalLayoutGroup>("row", spacing, alignment);

    internal RectTransform BeginColumn(float spacing = 4f) => BeginGroup<VerticalLayoutGroup>("column", spacing, TextAnchor.UpperLeft);

    private RectTransform BeginGroup<T>(string name, float spacing, TextAnchor alignment) where T : HorizontalOrVerticalLayoutGroup
    {
        var rect = UiComponentFactory.CreateRect(name, CurrentContainer);
        ConfigureLayout(rect.gameObject.AddComponent<T>(), spacing, alignment);
        _containers.Push(rect);
        return rect;
    }

    internal UiPanel BeginPanel(float width, float height, float padding, float spacing)
    {
        var panel = ConfigurePanel(_factory.CreatePanel(CurrentContainer).Require(), width, height, TextAnchor.MiddleCenter, padding, spacing);
        _containers.Push(panel.Rect);
        return panel;
    }

    internal static UiPanel ConfigurePanel(UiPanel panel, float width, float height, TextAnchor alignment, float padding, float spacing)
    {
        var layout = panel.Root.GetComponent<VerticalLayoutGroup>() ?? panel.Root.AddComponent<VerticalLayoutGroup>();
        ConfigureLayout(layout, spacing, alignment);
        var inset = Mathf.RoundToInt(padding);
        layout.padding = new RectOffset(inset, inset, inset, inset);
        var size = panel.Layout;
        if (width > 0f) panel.SetFixedWidth(width);
        else size.flexibleWidth = 1f;
        if (height > 0f)
        {
            size.minHeight = size.preferredHeight = height;
            size.flexibleHeight = 0f;
        }
        return panel;
    }

    internal void BeginGrid(int columns, float cellWidth, float cellHeight, float spacing = 4f)
    {
        var rect = UiComponentFactory.CreateRect("grid", CurrentContainer);
        var grid = rect.gameObject.AddComponent<GridLayoutGroup>();
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = Mathf.Max(1, columns);
        grid.cellSize = new Vector2(cellWidth, cellHeight);
        grid.spacing = new Vector2(spacing, spacing);
        _containers.Push(rect);
    }

    internal UiScrollView BeginScroll(float height)
    {
        var view = _factory.CreateScrollView(CurrentContainer).Require();
        var layout = view.Layout;
        layout.preferredHeight = height;
        layout.flexibleWidth = 1f;
        _containers.Push(view.Content);
        return view;
    }

    internal void AddFlexibleSpace()
    {
        var layout = UiComponentFactory.CreateRect("flexible_space", CurrentContainer).gameObject.AddComponent<LayoutElement>();
        if (CurrentContainer.GetComponent<HorizontalLayoutGroup>() != null) layout.flexibleWidth = 1f;
        else layout.flexibleHeight = 1f;
    }

    internal void End() => _containers.Pop();

    internal static void Clear(RectTransform container)
    {
        if (container == null) return;
        for (var index = container.childCount - 1; index >= 0; index--)
        {
            var child = container.GetChild(index);
            child.gameObject.SetActive(false);
            child.SetParent(null, false);
            UnityEngine.Object.Destroy(child.gameObject);
        }
    }

    private static void ConfigureLayout(HorizontalOrVerticalLayoutGroup layout, float spacing, TextAnchor alignment)
    {
        layout.spacing = spacing;
        layout.childAlignment = alignment;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
    }
}
