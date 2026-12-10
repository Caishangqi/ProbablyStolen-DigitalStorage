using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Ui;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Host;

/// <summary>Prepares a terminal page and its docks without retiring the current presentation.</summary>
public interface ITerminalPagePresenter
{
    /// <summary>Whether this presentation still belongs to the current game session.</summary>
    bool IsSessionCurrent { get; }
    /// <summary>Builds a candidate for the proposed page. A failure releases candidate resources and leaves the current page active.</summary>
    IUiPreparedPage? Prepare(UiPageSnapshot? current, UiPageSnapshot proposed, object? state);
    /// <summary>Captures the current view state.</summary>
    object? StoreState();
    /// <summary>The selection in the current view.</summary>
    IReadOnlyList<DisplayEntry> Selection { get; }
    /// <summary>Clears the current view selection.</summary>
    void ClearSelection();
    /// <summary>Shows feedback on the current view.</summary>
    void ShowMessage(string textKey);
    /// <summary>Requests an ordinary refresh of the active rails.</summary>
    void RefreshButtons();
    /// <summary>Notifies the current view of a changed setting.</summary>
    void SettingChanged(string settingName);
}
