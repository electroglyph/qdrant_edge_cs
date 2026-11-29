using System.Text.Json;

namespace Qdrant.Edge.Tests;

/// <summary>The high-depth JSON context writes a valid 64-stage prefetch tree
/// that the default 64-deep cap would reject.</summary>
public sealed class AuditJsonDepthTests
{
    [Fact]
    public void Query_SixtyFourPrefetchStages_ReturnsSeededPoint()
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        using EdgeShard shard = EdgeShard.Create(TestHelpers.TempDir(), TestHelpers.FourDimDotConfig());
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
}
