using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Energy;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;

/// <summary>
/// The passive generators of one network. Only one counts: the current one stays until a strictly stronger one
/// joins; every other generator is suppressed.
/// </summary>
public sealed class PassiveGenerators
{
    private readonly List<IPassiveEnergyGenerator> _generators = new();
    private IPassiveEnergyGenerator? _current;

    /// <summary>Adds a generator; adding it twice has no effect.</summary>
    public void Add(IPassiveEnergyGenerator generator)
    {
        if (generator == null) throw new ArgumentNullException(nameof(generator));
        if (!_generators.Contains(generator)) _generators.Add(generator);
    }

    /// <summary>Removes a generator; when it was the current one, another is chosen at the next cycle start.</summary>
    public void Remove(IPassiveEnergyGenerator generator)
    {
        if (generator == null) throw new ArgumentNullException(nameof(generator));
        _generators.Remove(generator);
        if (ReferenceEquals(_current, generator)) _current = null;
    }

    /// <summary>Chooses the generator that counts this cycle and suppresses the others.</summary>
    public void OnCycleStart()
    {
        foreach (var generator in _generators)
        {
            if (ReferenceEquals(_current, generator))
            {
                generator.SetSuppressed(false);
            }
            else if (_current == null || generator.GetRate() > _current.GetRate())
            {
                _current?.SetSuppressed(true);
                _current = generator;
                generator.SetSuppressed(false);
            }
            else
            {
                generator.SetSuppressed(true);
            }
        }
    }

    /// <summary>Stores the current generator's output for the cycle.</summary>
    /// <returns>The amount stored.</returns>
    public double OnCycleEnd(IEnergyService energy)
    {
        if (energy == null) throw new ArgumentNullException(nameof(energy));
        if (_current == null || _current.IsSuppressed()) return 0;
        var rate = _current.GetRate();
        if (double.IsNaN(rate) || rate <= 0) return 0;
        return rate - energy.InjectPower(rate, Actionable.Modulate);
    }
}
