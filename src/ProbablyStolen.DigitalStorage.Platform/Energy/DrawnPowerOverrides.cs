using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Platform.Energy;

/// <summary>
/// Temporarily sets machines' <c>machinery_drawn_power</c>, the nightly draw the game prices a Current Converter by,
/// and puts back exactly what was there before: a missing tag stays missing and a disabled one stays disabled.
/// </summary>
/// <remarks>
/// The game prices from the derived tag view, which only picks up an added or removed tag when it is rebuilt; it is
/// rebuilt without the shape validation, so the machine stays where it is.
/// </remarks>
internal sealed class DrawnPowerOverrides
{
    private readonly Dictionary<GameItem, Entry> _entries = new();

    /// <summary>Gets the number of machines whose draw is overridden.</summary>
    internal int Count => _entries.Count;

    /// <summary>
    /// Sets the draw of <paramref name="machine"/>. The value to restore is remembered on the first call, and again when
    /// something else, such as a module, changed the draw since the last call.
    /// </summary>
    internal void Apply(GameItem machine, int amount)
    {
        if (machine == null) throw new ArgumentNullException(nameof(machine));
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
        var original = _entries.TryGetValue(machine, out var entry) && Holds(machine, entry.Written)
            ? entry.Original : Read(machine);
        machine.ModifyTag(MachineryHelper.MACHINERY_DRAWN_POWER, tag => tag.Enable().SetInt(amount), skipValidate: true);
        machine.SyncModifiedState();
        _entries[machine] = new Entry(original, amount);
    }

    /// <summary>Gets the draw last written to <paramref name="machine"/>, or null when it is not overridden.</summary>
    internal int? Written(GameItem machine) => _entries.TryGetValue(machine, out var entry) ? entry.Written : null;

    /// <summary>Puts back the draw of every overridden machine not in <paramref name="keep"/>.</summary>
    internal void RestoreExcept(ICollection<GameItem> keep, Action<Exception> failed)
    {
        foreach (var machine in _entries.Keys.Where(machine => !keep.Contains(machine)).ToList()) Restore(machine, failed);
    }

    /// <summary>Puts every overridden draw back; a machine that fails does not stop the others.</summary>
    internal void RestoreAll(Action<Exception> failed)
    {
        foreach (var machine in _entries.Keys.ToList()) Restore(machine, failed);
    }

    /// <summary>Drops every override without writing; for items of a game that was left.</summary>
    internal void Forget() => _entries.Clear();

    private void Restore(GameItem machine, Action<Exception> failed)
    {
        var original = _entries[machine].Original;
        _entries.Remove(machine);
        try
        {
            if (!original.Present) machine.state?.dict.Remove(MachineryHelper.MACHINERY_DRAWN_POWER);
            else
                machine.ModifyTag(MachineryHelper.MACHINERY_DRAWN_POWER, tag =>
                {
                    tag.SetInt(original.Value);
                    if (original.Enabled) tag.Enable();
                    else tag.Disable();
                }, skipValidate: true);
            machine.SyncModifiedState();
        }
        catch (Exception error)
        {
            failed(error);
        }
    }

    // Read the saved state directly: GetTagReadonly adds missing entries to the derived tag dictionary.
    private static Original Read(GameItem machine) =>
        machine.state?.dict is { } tags && tags.TryGetValue(MachineryHelper.MACHINERY_DRAWN_POWER, out var tag) && tag != null
            ? new Original(true, tag.IsEnabled(), tag.GetInt())
            : new Original(false, false, 0);

    private static bool Holds(GameItem machine, int written) =>
        machine.state?.dict is { } tags && tags.TryGetValue(MachineryHelper.MACHINERY_DRAWN_POWER, out var tag) &&
        tag != null && tag.IsEnabled() && tag.GetInt() == written;

    private readonly struct Entry
    {
        internal Entry(Original original, int written)
        {
            Original = original;
            Written = written;
        }

        internal Original Original { get; }

        internal int Written { get; }
    }

    private readonly struct Original
    {
        internal Original(bool present, bool enabled, int value)
        {
            Present = present;
            Enabled = enabled;
            Value = value;
        }

        internal bool Present { get; }

        internal bool Enabled { get; }

        internal int Value { get; }
    }
}
