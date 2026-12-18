using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Commerce;

internal static class DigitalStorageBuybackTerms
{
    internal const int VisitBudget = 800;

    internal static IEnumerable<string> BuyingIds => StorageTier.All.Select(tier => tier.ComponentId);
}
