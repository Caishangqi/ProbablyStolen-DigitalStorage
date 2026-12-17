using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>
/// A root source that can find the root at one position without listing them all. The answer must equal looking the
/// position up in <see cref="IRootSource.Snapshot"/>.
/// </summary>
internal interface IRootLookup
{
    bool TryPeekAt(int page, int x, int y, out RootSnapshot root);
}
