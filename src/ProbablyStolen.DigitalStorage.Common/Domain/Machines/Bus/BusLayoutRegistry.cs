using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>Bus layouts by id; registration closes once content is frozen.</summary>
public sealed class BusLayoutRegistry
{
    private readonly Dictionary<string, BusLayoutDefinition> _layouts = new(StringComparer.Ordinal);

    /// <summary>Gets whether registration has closed.</summary>
    public bool IsFrozen { get; private set; }

    /// <summary>Registers a layout; throws when frozen or when the id is already taken.</summary>
    public void Register(BusLayoutDefinition definition)
    {
        if (definition == null) throw new ArgumentNullException(nameof(definition));
        if (IsFrozen) throw new InvalidOperationException("Bus layouts are frozen.");
        if (_layouts.ContainsKey(definition.Id)) throw new ArgumentException($"Bus layout '{definition.Id}' is already registered.", nameof(definition));
        _layouts.Add(definition.Id, definition);
    }

    /// <summary>Finds a layout by id.</summary>
    public bool TryGet(string id, out BusLayoutDefinition definition) => _layouts.TryGetValue(id ?? string.Empty, out definition!);

    /// <summary>Closes registration.</summary>
    public void Freeze() => IsFrozen = true;
}
