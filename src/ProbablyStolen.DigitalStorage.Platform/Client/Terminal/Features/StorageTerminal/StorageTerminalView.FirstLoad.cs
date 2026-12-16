using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Background;
using ProbablyStolen.DigitalStorage.Platform.Client.Rendering;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;

internal sealed partial class StorageTerminalView
{
    // Each worker gets enough items that its share outweighs being scheduled.
    private const int MinimumKeysPerChunk = 64;
    private static readonly BackgroundLane KeyLane = new();

    private TerminalLoadOverlay? _loadOverlay;
    private TerminalOfflineOverlay? _offlineOverlay;
    private TerminalFirstLoad? _firstLoad;
    private StorageService.SupplierStorage? _projectionRead;
    private StorageService.SupplierStorage? _inventory;
    private StorageService.SupplierStorage? _loadingInventory;
    private long _inventoryRevision;
    private bool _checkNetwork;
    private bool _resetInventory;
    private StorageScreenPage? _drawnPage;
    private int _loadShownFrame;
    private int _loadScrollRow;
    private TerminalFirstLoad.Attempt _nextLoadAttempt = TerminalFirstLoad.Attempt.First;
    private bool _ready;
    private bool _loadFailed;
    private LayoutParts? _layoutParts;

    // Splits the one main-thread layout step of a first load, so its log shows which part keeps the window waiting.
    private sealed class LayoutParts
    {
        internal string Projector = "none";
        internal int Entries;
        internal long Menu;
        internal long Attributes;
        internal long Project;
        internal long Screen;
        internal TerminalLayoutOutcome Keys;
        internal int KeysMissing;
        internal int KeysTaken;
        internal int KeysChunks;
        internal long KeysElapsed;
        internal long KeysWorkerMax;
        internal long KeysWorkerSum;
    }

    private bool AcceptsContentInput() => _ready && !_resetInventory && !_suspended && _container != null &&
        Window.IsVisible && _host.IsCurrentSession();

    private bool AcceptsContentCommit() => !_checkNetwork && AcceptsContentInput();

    private bool IsLoadingContent() => !_ready && !_suspended && _bodyShownFrame.HasValue && _shell != null &&
        Window.IsVisible && _host.IsCurrentSession();

    private bool BlocksIdleContentInput() => IsLoadingContent() &&
        _loadOverlay?.Covers(Input.mousePosition, EventCamera()) == true && _host.Shield is { } shield &&
        SampleDropHandler.IsPointerOverWindow(Window, shield);

    private void SetContentInput(bool enabled)
    {
        if (_searchInput != null)
        {
            if (!enabled && _searchInput.isFocused) _searchInput.DeactivateInputField();
            _searchInput.interactable = enabled;
        }
        if (!enabled) _scrollbar?.SetRange(0, _screen.PageSize, 0);
    }

    private void ContentShown()
    {
        if (_suspended) return;
        _loadShownFrame = Time.frameCount;
        ShowDecorations();
    }

    private void ContentHidden()
    {
        _decorationRefresh.Hide();
        _inventory?.Dispose();
        _inventory = null;
        _drawnPage = null;
        if (_ready)
        {
            _loadScrollRow = _screen.ScrollRow;
            _ready = false;
            _resetInventory = true;
        }
        var load = _firstLoad;
        _firstLoad = null;
        load?.Dispose();
        _loadingInventory?.Dispose();
        _loadingInventory = null;
    }

    private void CheckNetwork()
    {
        if (!_checkNetwork) return;
        _checkNetwork = false;
        if (_resetInventory) return;
        try
        {
            _resetInventory = (_inventory ?? _loadingInventory)?.HasNetworkChanged() == true;
        }
        catch (Exception error)
        {
            _resetInventory = true;
            _services.WriteWarning($"terminal_network_check failed={error.GetType().Name}");
        }
    }

    private void BeginFirstLoad()
    {
        _ready = false;
        _checkNetwork = false;
        _resetInventory = false;
        _loadFailed = false;
        _nextLoadAttempt = TerminalFirstLoad.Attempt.First;
        ContentHidden();
        SetContentInput(false);
        HideHoverTooltip();
        SetDropHighlight(TerminalDropHighlight.Hidden);
        _loadOverlay?.Show();
        // GetWindow hides the root. OnEnable records the actual Show frame for the first painted content.
        _loadShownFrame = Time.frameCount;
    }

    private void StepFirstLoad()
    {
        if (_loadFailed || _loadShownFrame == Time.frameCount) return;
        if (_firstLoad == null)
        {
            _firstLoad = CreateFirstLoad(_nextLoadAttempt);
            _nextLoadAttempt = _firstLoad.NextAttempt;
        }
        var load = _firstLoad;
        load.Advance(() => IsCurrentLoad(load));
        if (!ReferenceEquals(load, _firstLoad)) return;
        if (load.State == TerminalLoadState.Complete)
        {
            _inputHighlighter?.Refresh();
            ShowDecorations();
        }
        if (load.State == TerminalLoadState.Pending)
        {
            _loadOverlay?.Present(load.Progress);
            return;
        }

        _firstLoad = null;
        var report = (load.State == TerminalLoadState.Complete ? _inventory : _loadingInventory)?.Report ?? default;
        _loadingInventory?.Dispose();
        if (load.State != TerminalLoadState.Failed) _loadingInventory = null;
        Diagnostics?.Record("terminal_first_load",
            $"result={load.State} longest_slice_ms={Milliseconds(load.LongestSlice):F2} " +
            $"longest_budget_ms={Milliseconds(load.LongestBudget):F2} slices={load.Slices} " +
            $"elapsed_ms={Milliseconds(load.ElapsedTicks):F2} busy_ms={Milliseconds(load.BusyTicks):F2} " +
            $"cells={report.Cells} cells_read={report.CellsRead} pages_read={report.Reads.Pages} " +
            $"roots_read={report.Reads.Roots} roots_kept={report.Reads.Kept} roots_saved={report.Reads.Saved} " +
            $"identify_ms={Milliseconds(report.Reads.IdentifyTicks):F2} " +
            $"records_preparsed={report.Reads.Preparsed} identify_parse_ms={Milliseconds(report.Reads.ParseTicks):F2} " +
            $"identify_match_ms={Milliseconds(report.Reads.SavedTicks - report.Reads.ParseTicks):F2} " +
            $"identify_keep_ms={Milliseconds(report.Reads.KeepTicks):F2} " +
            $"identify_full_ms={Milliseconds(report.Reads.FullTicks):F2} " +
            $"connect_ms={Milliseconds(load.TicksFor(TerminalLoadStage.Connect)):F2} " +
            $"cells_ms={Milliseconds(load.TicksFor(TerminalLoadStage.Cells)):F2} " +
            $"entries_ms={Milliseconds(load.TicksFor(TerminalLoadStage.Entries)):F2} " +
            $"layout_outcome={load.LayoutOutcome} layout_elapsed_ms={Milliseconds(load.LayoutElapsedTicks):F2} " +
            $"layout_main_ms={Milliseconds(load.TicksFor(TerminalLoadStage.Layout)):F2} " +
            $"layout_worker_ms={Milliseconds(load.LayoutWorkerTicks):F2} " +
            $"icons_ms={Milliseconds(load.TicksFor(TerminalLoadStage.Icons)):F2} " +
            $"validate_ms={Milliseconds(load.TicksFor(TerminalLoadStage.Validate)):F2}");
        if (load.State == TerminalLoadState.Obsolete)
        {
            _nextLoadAttempt = load.NextAttempt;
            _loadOverlay?.Show();
        }
        if (load.State == TerminalLoadState.Failed)
        {
            _loadFailed = true;
            var error = load.Error;
            var context = $"last_stage={load.Progress.Stage} failed={error?.GetType().Name ?? "obsolete_limit"}";
            _services.WriteWarning($"terminal_first_load {context}");
            _loadOverlay?.Failed();
            if (error != null && _services.Log.IsEnabled(LogVerbosity.Verbose))
            {
                try { _services.Log.Verbose("terminal_first_load_exception", $"{context}{Environment.NewLine}{error}"); }
                catch (Exception diagnosticError) when (diagnosticError is not OutOfMemoryException &&
                    diagnosticError is not StackOverflowException && diagnosticError is not AccessViolationException)
                {
                    _services.WriteWarning($"terminal_first_load exception_format_failed={diagnosticError.GetType().Name}");
                }
            }
        }
    }

    private bool IsCurrentLoad(TerminalFirstLoad? load) => ReferenceEquals(load, _firstLoad) && !_suspended &&
        _container != null && Window.IsVisible && _host.IsCurrentSession();

    private TerminalFirstLoad CreateFirstLoad(TerminalFirstLoad.Attempt attempt)
    {
        var read = _loadingInventory = _services.BeginRead();
        var inventoryRevision = _inventoryRevision;
        var pictures = new Dictionary<Key, ItemPicture>();
        StorageMenu? menu = null;
        StorageScreen? screen = null;
        long pipelineRevision = -1;
        long filterRevision = -1;
        long searchRevision = -1;
        var sortOrder = _services.Settings.SortOrder;
        var sortDirection = _services.Settings.SortDirection;
        var shownTypes = ShownKeyTypes();
        string? query = null;
        int row = 0;
        int rows = 0;
        TerminalFirstLayout.Result? background = null;
        IProjectionStage? layoutProjector = null;
        var parts = new LayoutParts();
        TerminalFirstLoad? load = null;
        load = new TerminalFirstLoad(Steps(), Commit, Stopwatch.GetTimestamp,
            () => TerminalFirstLoad.BudgetFor(Time.unscaledDeltaTime, Stopwatch.Frequency), attempt);
        return load;

        IEnumerable<TerminalLoadProgress> Steps()
        {
            foreach (var progress in read.Load()) yield return progress;
            if (read.Snapshot is not { } snapshot) yield break;
            searchRevision = _services.Search.ConfigurationRevision;
            var prepared = new TerminalEntry[snapshot.Entries.Count];
            for (var i = 0; i < prepared.Length; i++)
            {
                var entry = snapshot.Entries[i];
                prepared[i] = new TerminalEntry(entry.Key, entry.Amount, entry.DisplayName, entry.SpriteKey,
                    entry.SpriteWidth, entry.SpriteHeight, entry.Serial, Prepared(entry.Document), entry.TotalUnits);
                yield return new TerminalLoadProgress(TerminalLoadStage.Entries, i + 1, prepared.Length);
            }

            pipelineRevision = _host.Pipeline.Revision;
            filterRevision = _host.Pipeline.FilterRevision;
            query = _services.SearchText;
            row = _loadScrollRow;
            rows = _host.Rows;
            _attributes.Clear();
            var inBackground = attempt.AllowsBackgroundLayout && snapshot.Online &&
                prepared.Length >= TerminalFirstLayout.MinimumEntries;
            layoutProjector = _host.Pipeline.ActiveProjection(_host.Context);
            parts.Projector = layoutProjector == null ? "none" : _host.Pipeline.StageId(layoutProjector) ?? "none";
            Func<IReadOnlyList<TerminalEntry>, IReadOnlyList<ProjectedGroup>>? detached = null;
            var attributesComplete = false;
            if (inBackground && layoutProjector is IPrecomputedProjection precomputed && _host.Context is { } context)
            {
                if (!IsCurrentLoad(load) || !PresentationIsCurrent()) yield break;
                var attributes = ReadAttributes(precomputed, prepared, read, parts, out attributesComplete);
                var work = PrepareKeys(precomputed, context, prepared, attributes);
                parts.KeysMissing = work?.Count ?? 0;
                if (work != null && work.Count >= TerminalFirstLayout.MinimumEntries)
                {
                    var chunks = BackgroundBatch.ChunksFor(work.Count, MinimumKeysPerChunk, Environment.ProcessorCount);
                    var submittedAt = Stopwatch.GetTimestamp();
                    using var batch = BackgroundBatch.TryStart(KeyLane, chunks, (chunk, check) =>
                    {
                        var (start, end) = BackgroundBatch.Range(chunk, chunks, work.Count);
                        for (var index = start; index < end; index++)
                        {
                            check();
                            work.Compute(index);
                        }
                    }, submittedAt, Stopwatch.Frequency, _services.ModId, static (modId, run) => ModHelper.RunInBackground(modId, run));
                    parts.KeysChunks = chunks;
                    if (batch == null) parts.Keys = TerminalLayoutOutcome.RejectedOrBusy;
                    else
                    {
                        var applied = false;
                        try
                        {
                            long finishedAt;
                            while (!batch.TryFinish(finishedAt = Stopwatch.GetTimestamp()))
                            {
                                yield return new TerminalLoadProgress(TerminalLoadStage.Keys, work.Computed, work.Count,
                                    yieldFrame: true);
                                if (!PresentationIsCurrent()) yield break;
                            }
                            applied = true;
                            if (!batch.IsModCancelled) parts.KeysTaken = work.Apply();
                            parts.KeysElapsed = finishedAt - submittedAt;
                            parts.KeysWorkerMax = batch.LongestWorkerTicks;
                            parts.KeysWorkerSum = batch.TotalWorkerTicks;
                            parts.Keys = batch.IsModCancelled ? TerminalLayoutOutcome.CancelledFallback :
                                parts.KeysTaken == work.Count ? TerminalLayoutOutcome.Succeeded :
                                batch.AnyFailed ? TerminalLayoutOutcome.FailedFallback : TerminalLayoutOutcome.TimeoutFallback;
                        }
                        finally
                        {
                            // Keys finished before the wait was left are right for their values whatever the window does.
                            if (!applied && !batch.IsModCancelled) work.Apply();
                        }
                    }
                    if (!IsCurrentLoad(load) || !PresentationIsCurrent()) yield break;
                }
                else if (work != null)
                {
                    // Too few to be worth a worker: computed here, so the layout can still go to the background.
                    var computeStart = Stopwatch.GetTimestamp();
                    for (var index = 0; index < work.Count; index++) work.Compute(index);
                    parts.KeysTaken = work.Apply();
                    parts.Project += Stopwatch.GetTimestamp() - computeStart;
                }
                var detachStart = Stopwatch.GetTimestamp();
                detached = _host.Pipeline.Detach(prepared, context, attributes);
                parts.Project += Stopwatch.GetTimestamp() - detachStart;
            }
            if (inBackground && (layoutProjector == null || detached != null))
            {
                if (!IsCurrentLoad(load) || !PresentationIsCurrent()) yield break;
                var queuedAt = Stopwatch.GetTimestamp();
                using var layout = TerminalFirstLayout.TryStart(prepared, snapshot.StorageUnavailable, sortOrder,
                    sortDirection, new StorageViewPlan(_host.Pipeline.DetachFilter(_host.Context), detached),
                    ShownPredicate(shownTypes), queuedAt,
                    _services.ModId, static (modId, work) => ModHelper.RunInBackground(modId, work));
                if (layout == null) load!.RejectLayoutSubmission();
                else
                {
                    load!.BeginLayoutSubmission(queuedAt);
                    TerminalFirstLayout.Result? result;
                    long finishedAt;
                    while (!layout.TryFinish(finishedAt = Stopwatch.GetTimestamp(), out result))
                    {
                        yield return new TerminalLoadProgress(TerminalLoadStage.Layout, yieldFrame: true);
                        if (!PresentationIsCurrent()) yield break;
                    }
                    var built = result?.Menu;
                    if (built != null && ReferenceEquals(_host.Pipeline.ActiveProjection(_host.Context), layoutProjector))
                    {
                        background = result;
                        menu = built;
                        // The menu was built with the detached plan; later refreshes filter and group with the live one.
                        menu.BindPlan(MainPlan(attributesComplete ? layoutProjector : null));
                    }
                    var outcome = result switch
                    {
                        null => TerminalLayoutOutcome.TimeoutFallback,
                        { IsCancelled: true } when built == null => TerminalLayoutOutcome.CancelledFallback,
                        _ when built == null => TerminalLayoutOutcome.FailedFallback,
                        _ when background == null => TerminalLayoutOutcome.Obsolete,
                        _ => TerminalLayoutOutcome.Succeeded
                    };
                    load.FinishLayout(outcome, finishedAt, result?.WorkerTicks ?? 0);
                }
                if (!IsCurrentLoad(load) || !PresentationIsCurrent()) yield break;
            }

            screen = new StorageScreen(Columns, rows, _services.Search);
            screen.SetSearchText(query);
            screen.SetPresentationRevision(pipelineRevision);
            _projectionRead = read;
            _layoutParts = parts;
            parts.Entries = prepared.Length;
            try
            {
                if (menu == null)
                {
                    var menuStart = Stopwatch.GetTimestamp();
                    menu = new StorageMenu();
                    menu.SetSort(sortOrder, sortDirection);
                    menu.SetKeyTypes(ShownPredicate(shownTypes));
                    menu.SetPlan(MainPlan());
                    menu.BroadcastChanges(new TerminalInventorySnapshot(snapshot.Online, prepared, snapshot.StorageUnavailable,
                        snapshot.OfflineReason));
                    parts.Menu = Stopwatch.GetTimestamp() - menuStart;
                }
                var screenStart = Stopwatch.GetTimestamp();
                if (menu.GetLinkState().IsConnected) screen.SetEntriesInOrder(menu.GetEntries());
                else screen.SetOffline();
                screen.SetScroll(row);
                screen.GetPage();
                parts.Screen = Stopwatch.GetTimestamp() - screenStart;
            }
            finally
            {
                _projectionRead = null;
                _layoutParts = null;
            }
            var page = screen.GetPage();
            Record();
            yield return new TerminalLoadProgress(TerminalLoadStage.Layout);

            var iconCount = page.Slots.Count(slot => slot.Amount > 0);
            var preparedCount = 0;
            var keptCount = 0;
            var capturedCount = 0;
            long captureTicks = 0;
            for (var index = 0; index < page.Slots.Count; index++)
            {
                var slot = page.Slots[index];
                ItemPicture? picture = null;
                if (slot.Entry is { } entry && slot.Amount > 0)
                {
                    if (!pictures.TryGetValue(entry.Key, out picture))
                    {
                        if (KeyType.Items().TryCast<ItemKey>(entry.Key) is not { } item) picture = KeyRendering.Picture(entry);
                        else if (TerminalPictures.TryGet(item, out picture)) keptCount++;
                        else
                        {
                            var captureStart = Stopwatch.GetTimestamp();
                            try
                            {
                                picture = ItemPictureCapture.CaptureSample(read.FindSample(item), entry.SpriteKey);
                                TerminalPictures.Keep(item, picture);
                            }
                            catch (Exception error) { picture = _pictureCapture.Failed(item, entry.SpriteKey, error); }
                            captureTicks += Stopwatch.GetTimestamp() - captureStart;
                            capturedCount++;
                        }
                        pictures.Add(entry.Key, picture);
                    }
                    preparedCount++;
                }
                DrawSlot(index, slot, picture);
                yield return new TerminalLoadProgress(TerminalLoadStage.Icons, preparedCount, iconCount);
            }
            Diagnostics?.Record("terminal_first_icons",
                $"slots={iconCount} kept={keptCount} captured={capturedCount} capture_ms={Milliseconds(captureTicks):F2}");
            yield return new TerminalLoadProgress(TerminalLoadStage.Validate);
        }

        void Record()
        {
            Diagnostics?.Record("terminal_first_layout",
                $"projector={parts.Projector} entries={parts.Entries} menu_ms={Milliseconds(parts.Menu):F2} " +
                $"attributes_ms={Milliseconds(parts.Attributes):F2} project_ms={Milliseconds(parts.Project):F2} " +
                $"screen_ms={Milliseconds(parts.Screen):F2} keys_outcome={parts.Keys} keys_missing={parts.KeysMissing} " +
                $"keys_taken={parts.KeysTaken} keys_chunks={parts.KeysChunks} keys_elapsed_ms={Milliseconds(parts.KeysElapsed):F2} " +
                $"keys_worker_max_ms={Milliseconds(parts.KeysWorkerMax):F2} keys_worker_sum_ms={Milliseconds(parts.KeysWorkerSum):F2}");
        }

        bool PresentationIsCurrent() => _inventoryRevision == inventoryRevision && _host.Pipeline.Revision == pipelineRevision &&
            _host.Pipeline.FilterRevision == filterRevision &&
            _services.Search.ConfigurationRevision == searchRevision && _services.Settings.SortOrder == sortOrder &&
            _services.Settings.SortDirection == sortDirection && _loadScrollRow == row && _host.Rows == rows &&
            _services.SearchText == query && ShownKeyTypes().SequenceEqual(shownTypes);

        bool Commit()
        {
            if (screen == null || menu == null || read.Snapshot is not { } snapshot || !PresentationIsCurrent())
                return false;
            if (background != null && (!ReferenceEquals(_host.Pipeline.ActiveProjection(_host.Context), layoutProjector) ||
                background.Menu == null || !IsCurrentLoad(load) || !PresentationIsCurrent())) return false;
            var page = screen.GetPage();
            DrawPageControls(page, snapshot.StorageUnavailable, screen.PageSize);
            if (!ReferenceEquals(_firstLoad, load) || !_host.IsCurrentSession() || !read.TryCommit()) return false;

            _screen = screen;
            _menu = menu;
            _pictures.Adopt(pictures);
            _pipelineRevision = pipelineRevision;
            _filterRevision = filterRevision;
            _searchRevision = searchRevision;
            _hoverContent = null;
            _storageUnavailable = snapshot.StorageUnavailable;
            _inventory = read;
            _loadingInventory = null;
            _drawnPage = page;
            _decorationRefresh.SetDisplayedPage(page, !_storageUnavailable);
            _messageKey = null;
            SetContentInput(true);
            _loadOverlay?.Hide();
            _ready = true;
            if (_layoutSelection is { } selection)
            {
                _layoutSelection = null;
                _dragController?.RestoreSelection(page.Entries.Select(entry => entry.Id).Where(selection.Contains).ToArray());
                NotifySelectionChanged();
            }
            return true;
        }
    }

    // Reads the projector's attributes once; the reader keeps them for every grouping that follows.
    private EntryAttributes ReadAttributes(IProjectionStage projector, IReadOnlyList<TerminalEntry> entries,
        StorageService.SupplierStorage read, LayoutParts parts, out bool complete)
    {
        var start = Stopwatch.GetTimestamp();
        _projectionRead = read;
        try { return _attributes.Read(entries, projector.RequiredAttributes, out complete); }
        finally
        {
            _projectionRead = null;
            parts.Attributes += Stopwatch.GetTimestamp() - start;
        }
    }

    // Takes the keys the projector still lacks. A projector that fails here is left to the projection, which reports
    // it as usual.
    private IProjectionWork? PrepareKeys(IPrecomputedProjection projector, TerminalContext context,
        IReadOnlyList<TerminalEntry> entries, EntryAttributes attributes)
    {
        try { return projector.Prepare(entries, context, attributes); }
        catch (Exception error) when (error is not OutOfMemoryException && error is not StackOverflowException)
        {
            _services.WriteDiagnostic($"terminal_projection_prepare failed={error.GetType().Name}");
            return null;
        }
    }

    internal GameItem? FindPresentationSample(ItemKey key) => (_projectionRead ?? _inventory)?.FindSample(key);

    private static double Milliseconds(long ticks) => ticks * 1000d / Stopwatch.Frequency;
}
