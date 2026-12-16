using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Api.Client.Tooltips;

/// <summary>A group of panels positioned and scrolled together around one source.</summary>
public interface IUiTooltip : IDisposable
{
    /// <summary>Adds a panel, or returns the existing panel without changing its order. Ties sort by id.</summary>
    UiTooltipPanel AddPanel(string id, int order);

    /// <summary>
    /// Replaces the badges drawn in a row above the group's anchor: the game's tooltip when the group follows it,
    /// otherwise the shown anchor. The panels keep clear of the row. An empty list removes the row.
    /// </summary>
    void SetBadges(IReadOnlyList<UiTooltipBadge> badges);

    /// <summary>Shows the panels around a screen position in Unity screen pixels.</summary>
    void Show(Vector2 screenPosition);

    /// <summary>Shows the panels around a UI anchor.</summary>
    void Show(RectTransform anchor);

    /// <summary>Handles an Alt wheel event when this tooltip overflows. Only one tooltip can consume it per frame.</summary>
    bool TryConsumeScroll(bool altHeld, float wheelDelta, int frameId);

    /// <summary>Hides the group while retaining its panels.</summary>
    void Hide();
}
