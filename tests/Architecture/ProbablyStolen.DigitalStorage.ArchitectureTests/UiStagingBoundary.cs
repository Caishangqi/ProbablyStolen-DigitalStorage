using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client
{
    internal static class UiComponentFactory
    {
        internal static RectTransform CreateRect(string name) => new();
    }
}

namespace UnityEngine
{
    internal sealed class GameObject
    {
        private readonly Dictionary<Type, object> _components = new();
        internal bool activeSelf = true;
        internal bool activeInHierarchy => activeSelf;
        internal bool Destroyed;
        internal T AddComponent<T>() where T : new() => (T)(_components[typeof(T)] = new T()!);
        internal T? GetComponent<T>() where T : class => _components.GetValueOrDefault(typeof(T)) as T;
        internal void SetActive(bool active) => activeSelf = active;
    }

    internal sealed class RectTransform
    {
        internal readonly GameObject gameObject = new();
        internal bool FailMeasurement;
        private int _siblingIndex;
        internal T? GetComponent<T>() where T : class => gameObject.GetComponent<T>();
        internal void SetParent(RectTransform parent, bool keepWorld) { }
        internal int GetSiblingIndex() => _siblingIndex;
        internal void SetSiblingIndex(int index) => _siblingIndex = index;
    }

    internal static class Object
    {
        internal static void Destroy(object target)
        {
            if (target is GameObject root) root.Destroyed = true;
        }
    }

    internal sealed class CanvasGroup
    {
        internal float alpha;
        internal bool interactable;
        internal bool blocksRaycasts;
    }

    internal enum TextAnchor { UpperLeft }
}

namespace UnityEngine.UI
{
    internal sealed class LayoutElement
    {
        internal bool ignoreLayout;
    }

    internal sealed class VerticalLayoutGroup
    {
        internal TextAnchor childAlignment;
        internal bool childControlWidth;
        internal bool childControlHeight;
        internal bool childForceExpandWidth;
        internal bool childForceExpandHeight;
    }

    internal static class LayoutRebuilder
    {
        internal static void ForceRebuildLayoutImmediate(RectTransform rect)
        {
            if (rect.FailMeasurement) throw new InvalidOperationException("measure");
        }
    }
}

namespace UnityEngine.EventSystems
{
    internal sealed class EventSystem
    {
        internal static EventSystem? current => null;
        internal GameObject? currentSelectedGameObject { get; private set; }
        internal void SetSelectedGameObject(GameObject? selected) => currentSelectedGameObject = selected;
    }
}

namespace TMPro
{
    internal sealed class TMP_InputField
    {
        internal bool isFocused => false;
        internal bool isActiveAndEnabled => true;
        internal void ActivateInputField() { }
    }
}
