namespace Qdrant.Edge.Tests;

public sealed class ScoreThresholdNativeTests : TestWithTempDirectories
{
    [Fact]
    public void Rrf_ExcludesHitsEqualToScoreThreshold() =>
        VerifyStrictThreshold(ScoringQuery.CreateFusion(Fusion.Rrf(2)));

    [Fact]
    public void Dbsf_ExcludesHitsEqualToScoreThreshold() =>
        VerifyStrictThreshold(ScoringQuery.CreateFusion(Fusion.Dbsf()));

    [Fact]
    public void Formula_ExcludesHitsEqualToScoreThreshold() =>
        VerifyStrictThreshold(ScoringQuery.Formula(Expression.Variable("$score")));

    private void VerifyStrictThreshold(ScoringQuery query)
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        using EdgeShard shard = EdgeShard.Create(TempDir(), TestHelpers.FourDimDotConfig());
        shard.Update(UpdateOperation.UpsertPoints([TestHelpers.FourDimPoint(17, 2, 0, 0, 0)]));
        ScoringQuery nearest = ScoringQuery.CreateVector(Query.Nearest(NamedVector.Dense([1, 0, 0, 0])));
        QueryRequest request = new()
        {
            Limit = 1,
            Prefetches = [new() { Limit = 1, Query = nearest }],
            Query = query,
        };

        ScoredPoint hit = Assert.Single(shard.Query(request));
        Assert.Empty(shard.Query(request with { ScoreThreshold = hit.Score }));
        Assert.Equal(hit.Id, Assert.Single(shard.Query(request with { ScoreThreshold = float.BitDecrement(hit.Score) })).Id);
    }
}
