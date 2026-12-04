using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Registries;

namespace ProbablyStolen.DigitalStorage.Api.Client;

internal static class TerminalRegistrationValidator
{
    internal static Identifier? InvalidId(IEnumerable<Identifier> ids, string owner)
    {
        var used = new HashSet<Identifier>();
        foreach (var id in ids)
            if (!string.Equals(id.Namespace, owner, StringComparison.Ordinal) || !used.Add(id)) return id;
        return null;
    }

    internal static Identifier? UnknownGroup(IEnumerable<TerminalActionDefinition> actions, ISet<Identifier> groups)
    {
        foreach (var action in actions)
            if (action.Placement.GroupId is { } group && !groups.Contains(group)) return group;
        return null;
    }
}
