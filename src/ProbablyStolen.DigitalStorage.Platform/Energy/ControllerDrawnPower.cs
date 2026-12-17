using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Platform.Energy;

/// <summary>
/// The only writer of a controller's native power tags. A controller declares its own configured draw, which the game
/// compares with a Hypertech battery's rated output; while the game prices a Current Converter, it declares the part
/// of the night the converter has to pay instead.
/// </summary>
/// <remarks>
/// The game reads the derived tag view, which only picks up a changed tag when it is rebuilt; it is rebuilt without
/// the shape validation, so the machine stays where it is.
/// </remarks>
internal sealed class ControllerDrawnPower
{
    private readonly Func<int> _configured;
    private readonly Dictionary<GameItem, int> _billed = new();

    /// <param name="configured">Reads the configured draw of one controller.</param>
    internal ControllerDrawnPower(Func<int> configured) =>
        _configured = configured ?? throw new ArgumentNullException(nameof(configured));

    /// <summary>Declares the controller's own draw, unless the game is pricing it.</summary>
    internal void Declare(GameItem controller)
    {
        if (_billed.ContainsKey(controller)) return;
        var draw = _configured();
        // Modules recalculate the draw from the base, so both must be right.
        var changed = Write(controller, MachineryHelper.MACHINERY_DRAWN_POWER_BASE, draw);
        changed |= Write(controller, MachineryHelper.MACHINERY_DRAWN_POWER, draw);
        if (changed) controller.SyncModifiedState();
    }

    /// <summary>Declares the amount the game prices the controller's converter by.</summary>
    internal void Bill(GameItem controller, int amount)
    {
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
        _billed[controller] = amount;
        if (Write(controller, MachineryHelper.MACHINERY_DRAWN_POWER, amount)) controller.SyncModifiedState();
    }

    /// <summary>Gets the amount last priced for <paramref name="controller"/>, or 0 when it is not priced.</summary>
    internal int Billed(GameItem controller) => _billed.TryGetValue(controller, out var amount) ? amount : 0;

    /// <summary>Ends pricing for every controller not in <paramref name="keep"/>; one failure does not stop the others.</summary>
    internal void ReleaseExcept(ICollection<GameItem> keep, Action<Exception> failed)
    {
        foreach (var controller in _billed.Keys.Where(controller => !keep.Contains(controller)).ToList())
        {
            _billed.Remove(controller);
            try { Declare(controller); }
            catch (Exception error) { failed(error); }
        }
    }

    /// <summary>Ends pricing for every controller.</summary>
    internal void ReleaseAll(Action<Exception> failed) => ReleaseExcept(Array.Empty<GameItem>(), failed);

    /// <summary>Drops the priced amounts without writing; for items of a game that was left.</summary>
    internal void Forget() => _billed.Clear();

    // Read the saved state directly: GetTagReadonly adds missing entries to the derived tag dictionary.
    private static bool Write(GameItem controller, string key, int amount)
    {
        if (controller.state?.dict is { } tags && tags.TryGetValue(key, out var tag) && tag != null && tag.IsEnabled() &&
            tag.GetInt() == amount) return false;
        controller.ModifyTag(key, state => state.Enable().SetInt(amount), skipValidate: true);
        return true;
    }
}
