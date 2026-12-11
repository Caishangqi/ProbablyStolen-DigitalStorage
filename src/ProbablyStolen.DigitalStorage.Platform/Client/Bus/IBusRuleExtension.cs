using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

internal interface IBusRuleExtension
{
    void Register(TerminalRegistry registry);

    Func<string, string?>? RuleBadges(IOBusWindow window);

    // Copy data owned by the extension before publishing the new rule IDs.
    bool SaveCopies(IOBusPart part, BusTags expected, BusConfig config, IReadOnlyList<(string Source, string Copy)> copies);

    void RulesSaved(GameItem bus, BusConfig config);
}
