namespace ProbablyStolen.DigitalStorage.Api.Integration;

/// <summary>Rejects a plugin when a required patch binding cannot be verified.</summary>
internal interface IPatchBindingRegistration
{
    void FailBinding(string reason);
}
