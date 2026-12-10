using System;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Ui;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>An open surface that can apply a staged refresh from shared UI settings.</summary>
internal interface IUiLayoutWindow
{
    bool IsLayoutSessionCurrent { get; }
    bool UsesPartitionSize { get; }
    TerminalSize PresentedSize { get; }
    UiBuildContext LayoutIdentity { get; }
    bool CanRefreshLayoutNow { get; }
    bool TryRefreshLayout(TerminalSize size, UiMetricsSnapshot metrics, Action? save = null);
}
