using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Keys;

/// <summary>Creates the handler of one key type for a storage view.</summary>
internal delegate ITerminalKeyHandler TerminalKeyHandlerFactory(ITerminalKeyHost host);

/// <summary>
/// The key handlers of one storage view, one per key type, created for it from the terminal's factories. A second
/// handler for the same key type is refused and logged.
/// </summary>
internal sealed class TerminalKeyHandlers
{
    private readonly Dictionary<KeyType, ITerminalKeyHandler> _handlers = new();
    private readonly List<ITerminalContainerHandler> _containers = new();

    /// <summary>Creates the handlers in factory order.</summary>
    internal TerminalKeyHandlers(IEnumerable<TerminalKeyHandlerFactory> factories, ITerminalKeyHost host,
        Action<string> diagnostic)
    {
        if (factories == null) throw new ArgumentNullException(nameof(factories));
        if (host == null) throw new ArgumentNullException(nameof(host));
        if (diagnostic == null) throw new ArgumentNullException(nameof(diagnostic));
        foreach (var factory in factories)
        {
            var handler = factory(host) ?? throw new InvalidOperationException("A key handler factory returned null.");
            if (_handlers.ContainsKey(handler.KeyType))
            {
                diagnostic($"terminal_key_handlers refused=handler type={handler.KeyType.Id} reason=duplicate");
                continue;
            }
            _handlers.Add(handler.KeyType, handler);
            if (handler is ITerminalContainerHandler container) _containers.Add(container);
        }
    }

    /// <summary>Gets the container handlers in factory order.</summary>
    internal IReadOnlyList<ITerminalContainerHandler> Containers => _containers;

    /// <summary>Gets the handler of the key's type, or null.</summary>
    internal ITerminalKeyHandler? Find(Key key) =>
        _handlers.TryGetValue((key ?? throw new ArgumentNullException(nameof(key))).GetKeyType(), out var handler)
            ? handler
            : null;
}
