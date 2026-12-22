namespace Qdrant.Edge.Tests;

public sealed class PrefetchScoreTests
{
    [Fact]
    public void QueryOmitsPrefetchResultsByDefault()
    {
        if (!NativeLoader.IsAvailable) return;

        Assert.Null(Run(new() { Limit = 2 }).Prefetch);
    }

    [Fact]
    public void FusionPreservesMissingHitsInPrefetchOrder()
    {
        if (!NativeLoader.IsAvailable) return;

        ScoredPoint hit = Run(new() { Limit = 2, WithPrefetchScores = true });
        Assert.Collection(hit.Prefetch!,
            first => Assert.Equal(6f, first?.Score),
            second => Assert.Null(second));
    }

    [Fact]
    public void RescoringPreservesNestedPrefetchScores()
    {
        if (!NativeLoader.IsAvailable) return;

        ScoredPoint hit = Run(new() { Limit = 2, WithPrefetchScores = true });
        PrefetchResult? inner = Assert.Single(hit.Prefetch![0]!.Prefetch!);
        Assert.Equal(10f, inner?.Score);
        Assert.Null(inner!.Prefetch);
    }

    [Fact]
    public void QueryReturnsScoresAtEverySupportedPrefetchDepth()
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        using EdgeShard shard = CreateShard();
        ScoringQuery query = ScoringQuery.CreateVector(Query.Nearest(NamedVector.Dense([3, 0, 0, 0])));
        Prefetch stage = new() { Limit = 1, Query = query };
        for (int i = 1; i < EdgeValidation.MaxQueryNestingDepth; i++)
        {
            stage = new() { Limit = 1, Query = query, Prefetches = [stage] };
        }

        ScoredPoint hit = Assert.Single(shard.Query(new()
        {
            Limit = 1,
            Query = query,
            Prefetches = [stage],
            WithPrefetchScores = true,
        }));

        IReadOnlyList<PrefetchResult?>? results = hit.Prefetch;
        for (int i = 0; i < EdgeValidation.MaxQueryNestingDepth; i++)
        {
            PrefetchResult? result = Assert.Single(results!);
            Assert.NotNull(result);
            Assert.Equal(hit.Score, result.Score);
            results = result.Prefetch;
        }

        Assert.Null(results);
    }

    [Fact]
    public void QueryBatchKeepsUnscoredHitsOnlyForRequestsThatAskForPrefetchScores()
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        using EdgeShard shard = CreateShard();
        QueryRequest request = new()
        {
            Limit = 1,
            Query = ScoringQuery.CreateFusion(Fusion.Rrf(2)),
            Prefetches = [new() { Limit = 1 }],
        };
        IReadOnlyList<IReadOnlyList<ScoredPoint>> batches = shard.QueryBatch(new()
        {
            Queries = [request with { WithPrefetchScores = true }, request],
        });

        PrefetchResult? stage = Assert.Single(Assert.Single(batches[0]).Prefetch!);
        Assert.NotNull(stage);
        Assert.Null(stage.Score);
        Assert.Null(Assert.Single(batches[1]).Prefetch);
    }

    private static EdgeShard CreateShard()
    {
        EdgeShard shard = EdgeShard.Create(TestHelpers.TempDir(), TestHelpers.FourDimDotConfig());
        shard.Update(UpdateOperation.UpsertPoints([TestHelpers.FourDimPoint(17, 2, 0, 0, 0)]));
        return shard;
    }

    private static ScoredPoint Run(QueryRequest request)
    {
        using EdgeShard shard = EdgeShard.Create(TestHelpers.TempDir(), TestHelpers.FourDimDotConfig());
        Point first = TestHelpers.FourDimPoint(17, 2, 0, 0, 0);
        Point second = TestHelpers.FourDimPoint(23, 0, 1, 0, 0);
        shard.Update(UpdateOperation.UpsertPoints([first, second]));

        static ScoringQuery Nearest(float x, float y) =>
            ScoringQuery.CreateVector(Query.Nearest(NamedVector.Dense([x, y, 0, 0])));

        return shard.Query(request with
        {
            Query = ScoringQuery.CreateFusion(Fusion.Rrf(2)),
            Prefetches =
            [
                new()
                {
                    Limit = 1,
                    Query = Nearest(3, 0),
                    Prefetches = [new() { Limit = 2, Query = Nearest(5, 0) }],
                },
                new() { Limit = 1, Query = Nearest(0, 1) },
            ],
        }).Single(hit => hit.Id == first.Id);
    }
}
