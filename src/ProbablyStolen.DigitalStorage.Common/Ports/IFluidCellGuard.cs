namespace ProbablyStolen.DigitalStorage.Common.Ports;

/// <summary>Protects a fluid cell whose contents could not be confirmed, so nothing writes to it again.</summary>
public interface IFluidCellGuard
{
    /// <summary>Marks the cell protected; its contents stay as they are and it stops being mounted.</summary>
    void Protect(int cellToken);
}
