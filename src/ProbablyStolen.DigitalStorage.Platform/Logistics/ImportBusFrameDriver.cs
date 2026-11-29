using System;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Calls the import bus coordinator once per frame, so slots marked by native item events run after the native
/// insertion has finished. The object lives for the mod's lifetime; the composition destroys it on dispose.
/// </summary>
internal sealed class ImportBusFrameDriver : MonoBehaviour
{
    private Action? _frame;
    private Action<Exception>? _report;
    private bool _reported;

    internal static ImportBusFrameDriver Create(Action frame, Action<Exception> report)
    {
        var host = new GameObject("Digital Storage Import Bus Frames");
        DontDestroyOnLoad(host);
        host.hideFlags = HideFlags.HideAndDontSave;
        var driver = host.AddComponent<ImportBusFrameDriver>();
        (driver._frame, driver._report) = (frame, report);
        return driver;
    }

    internal void Destroy()
    {
        _frame = null;
        if (this != null && gameObject != null) UnityEngine.Object.Destroy(gameObject);
    }

    private void Update()
    {
        try { _frame?.Invoke(); }
        catch (Exception error)
        {
            // One report is enough to diagnose; each slot run keeps its own state consistent.
            if (_reported) return;
            _reported = true;
            _report?.Invoke(error);
        }
    }
}
