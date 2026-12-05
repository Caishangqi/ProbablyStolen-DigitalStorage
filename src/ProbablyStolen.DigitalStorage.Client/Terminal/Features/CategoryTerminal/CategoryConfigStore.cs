using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;

/// <summary>The outcome of saving the player's categories.</summary>
public enum CategoryCommitResult
{
    /// <summary>The tag reads back as the saved configuration.</summary>
    Saved,

    /// <summary>The stored categories cannot be read or edited, so nothing was written.</summary>
    Refused,

    /// <summary>The configuration is too long to store; nothing was written.</summary>
    TooLarge,

    /// <summary>The terminal refused the write or the tag did not read back as written.</summary>
    WriteFailed
}

/// <summary>
/// Reads and writes one terminal's categories. A change counts only when the stored tag reads back as written; until
/// then the configuration read before stays in effect.
/// </summary>
public sealed class CategoryConfigStore
{
    private readonly ITerminalFeatureData _data;
    private readonly Action<string>? _diagnostic;
    private string? _cachedRaw;
    private TerminalCategoryReadResult? _cached;

    /// <summary>Creates a store over a terminal's data.</summary>
    /// <param name="data">The terminal's data.</param>
    /// <param name="diagnostic">Receives one line each time stored text is found unreadable; null drops it.</param>
    public CategoryConfigStore(ITerminalFeatureData data, Action<string>? diagnostic = null)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _diagnostic = diagnostic;
    }

    /// <summary>Reads the stored categories; the result is reused while the tag text does not change.</summary>
    public TerminalCategoryReadResult Read()
    {
        var raw = _data.Read(CategoryTerminalModule.ConfigTag);
        if (_cached != null && raw == _cachedRaw) return _cached;
        var result = TerminalCategoryCodec.Decode(raw);
        _cachedRaw = raw;
        _cached = result;
        if (result.Reason != null) _diagnostic?.Invoke($"terminal_categories unreadable reason={result.Reason}");
        if (result.DroppedRules > 0) _diagnostic?.Invoke($"terminal_categories dropped_rules={result.DroppedRules}");
        return result;
    }

    /// <summary>Writes a candidate configuration.</summary>
    public CategoryCommitResult TryCommit(TerminalCategoryConfig candidate)
    {
        if (candidate == null) throw new ArgumentNullException(nameof(candidate));
        var current = Read();
        if (current.Config == null) return CategoryCommitResult.Refused;
        if (!TerminalCategoryCodec.TryEncode(candidate, out var text)) return CategoryCommitResult.TooLarge;
        if (!_data.TryWrite(CategoryTerminalModule.ConfigTag, text)) return CategoryCommitResult.WriteFailed;
        var read = Read();
        return read.Status == TerminalCategoryReadStatus.Ok && TerminalCategoryCodec.TryEncode(read.Config!, out var again) &&
               again == text
            ? CategoryCommitResult.Saved
            : CategoryCommitResult.WriteFailed;
    }
}
