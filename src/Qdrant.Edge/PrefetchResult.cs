namespace Qdrant.Edge;

/// <summary>A point's result from a single prefetch stage.</summary>
/// <param name="Score">Stage score, or null for a stage that does not score points.</param>
/// <param name="Prefetch">Nested results in request order, or null for a leaf stage.</param>
public sealed record PrefetchResult(float? Score, IReadOnlyList<PrefetchResult?>? Prefetch);
