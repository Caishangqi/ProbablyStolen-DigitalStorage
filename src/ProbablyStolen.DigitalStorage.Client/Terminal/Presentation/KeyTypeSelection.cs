using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

/// <summary>
/// Which key types a terminal shows. At least one allowed type stays shown; types the player cannot use yet are left
/// out of the choices and never shown.
/// </summary>
public sealed class KeyTypeSelection
{
    /// <summary>The feature data key the selection is kept under.</summary>
    public const string DataKey = "key_type_selection";

    private readonly Action<KeyTypeSelection> _listener;
    private readonly Predicate<KeyType> _allowKeyType;
    private readonly HashSet<KeyType> _enabled = new();

    /// <summary>Creates a selection that shows every allowed type.</summary>
    public KeyTypeSelection(Action<KeyTypeSelection> listener, Predicate<KeyType> allowKeyType)
    {
        _listener = listener ?? throw new ArgumentNullException(nameof(listener));
        _allowKeyType = allowKeyType ?? throw new ArgumentNullException(nameof(allowKeyType));
        foreach (var type in Allowed()) _enabled.Add(type);
    }

    /// <summary>Shows or hides a type; hiding the last shown type does nothing.</summary>
    public void SetEnabled(KeyType type, bool enabled)
    {
        if (type == null) throw new ArgumentNullException(nameof(type));
        if (!_allowKeyType(type)) return;
        if (enabled ? !_enabled.Add(type) : EnabledSet().Count <= 1 || !_enabled.Remove(type)) return;
        _listener(this);
    }

    /// <summary>Gets whether an allowed type is shown.</summary>
    public bool IsEnabled(KeyType type) => type != null && _allowKeyType(type) && _enabled.Contains(type);

    /// <summary>Gets every allowed type with whether it is shown, in key type order.</summary>
    public IReadOnlyDictionary<KeyType, bool> Enabled() => Allowed().ToDictionary(type => type, IsEnabled);

    /// <summary>Gets the shown types in key type order.</summary>
    public IReadOnlyList<KeyType> EnabledSet() => Allowed().Where(IsEnabled).ToArray();

    /// <summary>Shows exactly the allowed types of <paramref name="selected"/>; an empty result keeps the current set.</summary>
    public void SetEnabledSet(IReadOnlyList<KeyType> selected)
    {
        if (selected == null) throw new ArgumentNullException(nameof(selected));
        var next = Allowed().Where(selected.Contains).ToArray();
        if (next.Length == 0 || next.SequenceEqual(EnabledSet())) return;
        _enabled.Clear();
        foreach (var type in next) _enabled.Add(type);
        _listener(this);
    }

    /// <summary>Gets a predicate that reads the selection when called.</summary>
    public Predicate<KeyType> EnabledPredicate() => IsEnabled;

    /// <summary>Writes the shown type ids, such as <c>items,fluids</c>.</summary>
    public void Write(ITerminalFeatureData data)
    {
        if (data == null) throw new ArgumentNullException(nameof(data));
        data.TryWrite(DataKey, string.Join(",", EnabledSet().Select(type => type.Id)));
    }

    /// <summary>Reads the shown types; missing or unknown data keeps the current set.</summary>
    public void Read(ITerminalFeatureData data)
    {
        if (data == null) throw new ArgumentNullException(nameof(data));
        var text = data.Read(DataKey);
        if (string.IsNullOrEmpty(text)) return;
        var ids = text!.Split(',');
        SetEnabledSet(KeyTypes.GetAll().Where(type => ids.Contains(type.Id, StringComparer.Ordinal)).ToArray());
    }

    /// <summary>Moves to the next choice: every allowed type, then each type alone, then every type again.</summary>
    public void Cycle()
    {
        var allowed = Allowed();
        if (allowed.Count < 2) return;
        var choices = new List<IReadOnlyList<KeyType>> { allowed };
        choices.AddRange(allowed.Select(type => (IReadOnlyList<KeyType>)new[] { type }));
        var current = EnabledSet();
        var index = choices.FindIndex(choice => choice.SequenceEqual(current));
        SetEnabledSet(choices[(index + 1) % choices.Count]);
    }

    private IReadOnlyList<KeyType> Allowed() => KeyTypes.GetAll().Where(type => _allowKeyType(type)).ToArray();
}
