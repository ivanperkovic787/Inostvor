using Inostvor.Core.Abstractions;

namespace Inostvor.Core.Services;

/// <summary>Katalog nesting strategija — rezolucija po id-u (obrazac kao PostProcessorCatalog).</summary>
public sealed class NestingStrategyProvider : INestingStrategyProvider
{
    public NestingStrategyProvider(IEnumerable<INestingStrategy> strategies)
    {
        ArgumentNullException.ThrowIfNull(strategies);
        Strategies = strategies.ToList();
    }

    public IReadOnlyList<INestingStrategy> Strategies { get; }

    public INestingStrategy? Find(string id)
        => Strategies.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.Ordinal));
}
