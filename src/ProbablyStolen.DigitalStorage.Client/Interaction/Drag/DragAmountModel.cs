using System;

namespace ProbablyStolen.DigitalStorage.Client.Interaction.Drag;

/// <summary>Maintains a temporary physical-piece request for one terminal icon drag.</summary>
public sealed class DragAmountModel
{
    private long _requested;

    /// <summary>Gets whether a quantity gesture is active.</summary>
    public bool IsActive => _requested > 0;
    /// <summary>Gets the current request, or zero when inactive.</summary>
    public long RequestedPieces => _requested;

    /// <summary>Starts a drag with one piece or the full available count.</summary>
    public bool Begin(long availablePieces, bool allPieces)
    {
        End();
        if (availablePieces <= 0) return false;
        _requested = allPieces ? availablePieces : 1;
        return true;
    }

    /// <summary>The step of a piece drag: one piece per wheel notch.</summary>
    public static readonly Func<long, long> Pieces = _ => 1;

    /// <summary>
    /// Moves the request by wheel notches and clamps it to current availability. Each notch moves by
    /// <paramref name="stepOf"/> of the amount it leaves, so a notch down from a unit boundary lands one step of the
    /// smaller unit below it.
    /// </summary>
    public long ApplyWheel(int wholeSteps, long currentAvailablePieces, Func<long, long> stepOf)
    {
        if (stepOf == null) throw new ArgumentNullException(nameof(stepOf));
        if (!IsActive || currentAvailablePieces <= 0)
        {
            End();
            return 0;
        }

        var requested = Math.Min(_requested, currentAvailablePieces);
        for (var notch = 0; notch < wholeSteps && requested < currentAvailablePieces; notch++)
        {
            var step = Step(stepOf, requested);
            requested = step > currentAvailablePieces - requested ? currentAvailablePieces : requested + step;
        }
        for (var notch = 0; notch > wholeSteps && requested > 1; notch--)
        {
            var step = Step(stepOf, requested - 1);
            requested = step >= requested ? 1 : requested - step;
        }

        _requested = requested;
        return _requested;
    }

    private static long Step(Func<long, long> stepOf, long amount)
    {
        var step = stepOf(amount);
        return step > 0 ? step : throw new InvalidOperationException("A wheel step must be positive.");
    }

    /// <summary>Halves the request with upward rounding and clamps it to current availability.</summary>
    public long Halve(long currentAvailablePieces)
    {
        if (!IsActive || currentAvailablePieces <= 0)
        {
            End();
            return 0;
        }

        var limited = Math.Min(_requested, currentAvailablePieces);
        _requested = limited / 2 + limited % 2;
        return _requested;
    }

    /// <summary>Clears the temporary request.</summary>
    public void End() => _requested = 0;
}
