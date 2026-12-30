using System.Text.Json;

namespace Qdrant.Edge.Tests;

/// <summary>Verifies that valid deep requests reach the engine.</summary>
public sealed class AuditJsonDepthTests : TestWithTempDirectories
{
    [Fact]
    public void Query_SixtyFourPrefetchStages_ReturnsSeededPoint()
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        using EdgeShard shard = EdgeShard.Create(TempDir(), TestHelpers.FourDimDotConfig());
        shard.Update(UpdateOperation.UpsertPoints([TestHelpers.FourDimPoint(7, 1f, 0f, 0f, 0f)]));
        ScoringQuery query = ScoringQuery.CreateVector(Query.Nearest(NamedVector.Dense([1f, 0f, 0f, 0f])));
        Prefetch inner = new() { Limit = 1, Query = query };
        for (int i = 1; i < 64; i++)
        {
            inner = new() { Limit = 1, Query = query, Prefetches = [inner] };
        }

        ScoredPoint hit = Assert.Single(shard.Query(new QueryRequest { Limit = 1, Query = query, Prefetches = [inner] }));
        Assert.Equal(PointId.FromNumber(7), hit.Id);
    }

    [Fact]
    public void QueryRequestSerialize_SixtyFourPrefetchStages_Succeeds()
    {
        Prefetch inner = new() { Limit = 10 };
        for (int i = 1; i < 64; i++)
        {
            inner = new Prefetch { Limit = 10, Prefetches = [inner] };
        }

        QueryRequest request = new() { Limit = 10, Prefetches = [inner] };
        request.Validate();
        string json = JsonSerializer.Serialize(request, EdgeJsonContext.Deep.QueryRequest);
        Assert.NotEmpty(json);
    }

    [Fact]
    public void Query_DeepPrefetchWithDeepFilter_ReturnsSeededPoint()
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        using EdgeShard shard = EdgeShard.Create(TempDir(), TestHelpers.FourDimDotConfig());
        Point point = TestHelpers.FourDimPoint(7, 1f, 0f, 0f, 0f);
        shard.Update(UpdateOperation.UpsertPoints([point]));
        Filter filter = new() { Must = [Condition.HasId([point.Id])] };
        foreach (int _ in Enumerable.Range(0, 64))
        {
            filter = new() { MinShould = new MinShould { Conditions = [Condition.NestedFilter(filter)], MinCount = 1 } };
        }

        ScoringQuery query = ScoringQuery.CreateVector(Query.Nearest(NamedVector.Dense([1f, 0f, 0f, 0f])));
        Prefetch innermost = new() { Limit = 1, Query = query, Filter = filter };
        foreach (int _ in Enumerable.Range(1, 63))
        {
            innermost = new() { Limit = 1, Query = query, Prefetches = [innermost] };
        }

        ScoredPoint hit = Assert.Single(shard.Query(new QueryRequest { Limit = 1, Query = query, Prefetches = [innermost] }));
        Assert.Equal(point.Id, hit.Id);
    }
}
