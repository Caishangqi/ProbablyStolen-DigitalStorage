namespace ProbablyStolen.DigitalStorage.Common.Contracts.Storage;

/// <summary>A machine whose storage priority players set; the machine mounts its storage at that priority.</summary>
public interface IPriorityHost
{
    /// <summary>Gets the current priority.</summary>
    int GetPriority();

    /// <summary>Stores a new priority, clamped to the allowed range.</summary>
    void SetPriority(int newValue);
}
