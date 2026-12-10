using System;
using ProbablyStolen.DigitalStorage.Client.Ui;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Keeps a locally measurable uGUI tree off the screen and out of input.</summary>
internal sealed class UiStaging
{
    private readonly CanvasGroup _group;

    internal UiStaging(GameObject root)
    {
        _group = root.AddComponent<CanvasGroup>();
        Hide();
    }

    internal void Hide() => SetVisible(false);
    internal void Show() => SetVisible(true);

    internal void Remove()
    {
        Show();
        if (_group != null) UnityEngine.Object.Destroy(_group);
    }

    private void SetVisible(bool visible)
    {
        if (_group == null) return;
        _group.alpha = visible ? 1f : 0f;
        _group.interactable = visible;
        _group.blocksRaycasts = visible;
    }

    internal static void Destroy(GameObject root)
    {
        if (root == null) return;
        root.SetActive(false);
        UnityEngine.Object.Destroy(root);
    }

    internal static (RectTransform Root, UiStaging Staging) CreateColumn(RectTransform parent, string name)
    {
        var root = UiComponentFactory.CreateRect(name);
        try
        {
            var staging = new UiStaging(root.gameObject);
            root.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            var column = root.gameObject.AddComponent<VerticalLayoutGroup>();
            column.childAlignment = TextAnchor.UpperLeft;
            column.childControlWidth = column.childControlHeight = true;
            column.childForceExpandWidth = column.childForceExpandHeight = false;
            root.SetParent(parent, false);
            return (root, staging);
        }
        catch
        {
            Destroy(root.gameObject);
            throw;
        }
    }

    // Keep the active branch in the hierarchy until the candidate is measured, fitted and bound.
    internal static bool TryReplace(RectTransform host, RectTransform? previous, string name, Action<RectTransform> build,
        Action fit, Action<RectTransform> publish, Action<string> warn, Action? restoreGeometry = null)
    {
        using var transaction = new UiBuildTransaction(default, warn);
        UiStaging staging;
        try
        {
            var (candidate, candidateStaging) = CreateColumn(host, name);
            staging = candidateStaging;
            transaction.Abandon(() => Destroy(candidate.gameObject));
            build(candidate);
            LayoutRebuilder.ForceRebuildLayoutImmediate(candidate);
            var oldLayout = previous != null ? previous.GetComponent<LayoutElement>() : null;
            var newLayout = candidate.GetComponent<LayoutElement>()!;
            var oldIgnored = oldLayout != null && oldLayout.ignoreLayout;
            transaction.Apply(() =>
            {
                if (oldLayout != null) oldLayout.ignoreLayout = true;
                newLayout.ignoreLayout = false;
                if (previous != null) candidate.SetSiblingIndex(previous.GetSiblingIndex());
                fit();
            }, () =>
            {
                if (oldLayout != null) oldLayout.ignoreLayout = oldIgnored;
                candidate.gameObject.SetActive(false);
                restoreGeometry?.Invoke();
            });
            transaction.Apply(staging.Show, staging.Hide);
            publish(candidate);
        }
        catch (Exception error)
        {
            transaction.Rollback();
            warn($"{name} redraw failed ({error.GetType().Name}): {error.Message}");
            return false;
        }

        transaction.Complete();
        if (previous != null) Destroy(previous.gameObject);
        staging.Remove();
        return true;
    }

    internal static Action CaptureFocus(params RectTransform[] roots)
    {
        var events = EventSystem.current;
        var selected = events == null ? null : events.currentSelectedGameObject;
        var input = selected == null ? null : selected.GetComponent<TMP_InputField>();
        var wasEditing = input != null && input.isFocused;
        var indices = Array.ConvertAll(roots, root => root.GetSiblingIndex());
        return () =>
        {
            for (var index = 0; index < roots.Length; index++)
                if (roots[index] != null) roots[index].SetSiblingIndex(indices[index]);
            if (events != null && (selected == null || selected.activeInHierarchy) && events.currentSelectedGameObject != selected)
                events.SetSelectedGameObject(selected);
            if (wasEditing && input != null && input.isActiveAndEnabled && !input.isFocused) input.ActivateInputField();
        };
    }
}
