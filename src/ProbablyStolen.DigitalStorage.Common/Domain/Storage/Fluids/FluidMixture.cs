using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// What a liquid container holds: the microlitres of each liquid, the temperature and the purity labels. Only liquids
/// with a positive amount are kept, in liquid order, so equal contents compare equal.
/// </summary>
public sealed class FluidMixture : IEquatable<FluidMixture>
{
    private static readonly SortedDictionary<FluidKey, long> NoComponents = new();

    /// <summary>An empty container at the game's empty-container temperature.</summary>
    public static readonly FluidMixture Empty = new(NoComponents, 0, EmptyTemperature, FluidLabels.None);

    /// <summary>The temperature the game gives a container that holds no liquid, in °C.</summary>
    public const double EmptyTemperature = 24.0;

    private readonly SortedDictionary<FluidKey, long> _components;

    private FluidMixture(SortedDictionary<FluidKey, long> components, long total, double temperature, FluidLabels labels)
    {
        _components = components;
        Total = total;
        TemperatureC = temperature;
        Labels = labels;
    }

    /// <summary>Creates a mixture; zero amounts are dropped.</summary>
    /// <exception cref="ArgumentOutOfRangeException">An amount is negative.</exception>
    /// <exception cref="OverflowException">The total does not fit a <see cref="long"/>.</exception>
    public static FluidMixture Of(IEnumerable<KeyValuePair<FluidKey, long>> components, double temperatureC = EmptyTemperature,
        FluidLabels? labels = null)
    {
        if (components == null) throw new ArgumentNullException(nameof(components));
        var sorted = new SortedDictionary<FluidKey, long>();
        long total = 0;
        foreach (var (key, amount) in components)
        {
            if (key == null) throw new ArgumentException("A liquid key is required.", nameof(components));
            if (amount < 0) throw new ArgumentOutOfRangeException(nameof(components), amount, "A liquid amount cannot be negative.");
            if (amount == 0) continue;
            sorted[key] = sorted.TryGetValue(key, out var current) ? checked(current + amount) : amount;
            total = checked(total + amount);
        }

        return new FluidMixture(sorted, total, temperatureC, labels ?? FluidLabels.None);
    }

    /// <summary>Creates a mixture of one liquid.</summary>
    public static FluidMixture Of(FluidKey key, long amount, double temperatureC = EmptyTemperature, FluidLabels? labels = null) =>
        Of(new[] { new KeyValuePair<FluidKey, long>(key, amount) }, temperatureC, labels);

    /// <summary>Gets the positive amounts in microlitres, in liquid order.</summary>
    public IReadOnlyDictionary<FluidKey, long> Components => _components;

    /// <summary>Gets the total microlitres.</summary>
    public long Total { get; }

    /// <summary>Gets the temperature in °C.</summary>
    public double TemperatureC { get; }

    /// <summary>Gets the purity labels.</summary>
    public FluidLabels Labels { get; }

    /// <summary>Gets whether no liquid is held.</summary>
    public bool IsEmpty => Total == 0;

    /// <summary>Gets the liquids held, in liquid order.</summary>
    public IReadOnlyCollection<FluidKey> Keys => _components.Keys;

    /// <summary>Gets the microlitres of one liquid.</summary>
    public long Get(FluidKey key) => key != null && _components.TryGetValue(key, out var amount) ? amount : 0;

    /// <summary>Gets this mixture with other labels.</summary>
    public FluidMixture WithLabels(FluidLabels labels) =>
        new(_components, Total, TemperatureC, labels ?? throw new ArgumentNullException(nameof(labels)));

    /// <summary>Gets this mixture at another temperature.</summary>
    public FluidMixture WithTemperature(double temperatureC) => new(_components, Total, temperatureC, Labels);

    /// <summary>Gets the amounts of both mixtures added; temperature and labels are this mixture's.</summary>
    public FluidMixture Plus(FluidMixture other)
    {
        if (other == null) throw new ArgumentNullException(nameof(other));
        return Of(_components.Concat(other._components), TemperatureC, Labels);
    }

    /// <summary>Gets this mixture without <paramref name="other"/>'s amounts.</summary>
    /// <exception cref="InvalidOperationException">A liquid would go below zero.</exception>
    public FluidMixture Minus(FluidMixture other)
    {
        if (other == null) throw new ArgumentNullException(nameof(other));
        var left = new Dictionary<FluidKey, long>(_components);
        foreach (var (key, amount) in other._components)
        {
            var current = left.TryGetValue(key, out var value) ? value : 0;
            if (amount > current) throw new InvalidOperationException("More liquid would be removed than is held.");
            left[key] = current - amount;
        }

        return Of(left, TemperatureC, Labels);
    }

    /// <summary>Gets whether both hold the same liquids, whatever their amounts.</summary>
    public bool SameLiquids(FluidMixture? other) => other != null && _components.Count == other._components.Count &&
        _components.Keys.All(other._components.ContainsKey);

    /// <summary>Gets whether both hold the same liquids in the same amounts, ignoring temperature and labels.</summary>
    public bool SameAmounts(FluidMixture? other) => other != null && Total == other.Total &&
        _components.Count == other._components.Count &&
        _components.All(entry => other._components.TryGetValue(entry.Key, out var amount) && amount == entry.Value);

    /// <inheritdoc />
    public bool Equals(FluidMixture? other) =>
        SameAmounts(other) && TemperatureC.Equals(other!.TemperatureC) && Labels.Equals(other.Labels);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as FluidMixture);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var (key, amount) in _components)
        {
            hash.Add(key);
            hash.Add(amount);
        }

        hash.Add(TemperatureC);
        hash.Add(Labels);
        return hash.ToHashCode();
    }
}
