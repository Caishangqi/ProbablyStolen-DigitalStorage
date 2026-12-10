using System;
using System.Collections.Generic;
using UnityEngine;
using ProbablyStolen.DigitalStorage.Api.Client.Tooltips;

namespace ProbablyStolen.DigitalStorage.Api.Client;

/// <summary>
/// UI extensions for one mod lifecycle. Use the service and dispose its handles on the Unity main thread.
/// Unity owners are released when destroyed. Other owners must dispose their handles explicitly.
/// </summary>
public interface IUiExtensionService
{
    /// <summary>Gets the current slot and dock measurements. Uses defaults until the settings and viewport are applied.</summary>
    UiMetricsSnapshot CurrentMetrics { get; }

    /// <summary>Subscribes to changes after the current snapshot. The callback is not called on subscription.</summary>
    IDisposable SubscribeMetrics(object owner, Action<UiMetricsChangedEventArgs> onChanged);

    /// <summary>Creates a tooltip group owned by a UI control.</summary>
    IUiTooltip CreateTooltip(RectTransform owner);

    /// <summary>Creates a tooltip group owned by a GameObject.</summary>
    IUiTooltip CreateTooltip(GameObject owner);

    /// <summary>Binds a plain-text hover tooltip to a raycastable UI control. Replaces this service's prior binding.</summary>
    IDisposable BindTooltip(RectTransform target, string text);

    /// <summary>Binds a plain-text hover tooltip to a raycastable GameObject. Replaces this service's prior binding.</summary>
    IDisposable BindTooltip(GameObject target, string text);

    /// <summary>Registers rectangles for tooltip layout to avoid. Use an id unique to your mod.</summary>
    IDisposable RegisterObstacle(string id, object owner, Func<IReadOnlyList<RectTransform>> provider);
}
