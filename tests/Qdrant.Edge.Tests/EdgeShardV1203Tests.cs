namespace Qdrant.Edge.Tests;

public sealed class EdgeShardV1203Tests
{
    [Fact]
    public void Query_DbsfWeights_FavorsTheHigherWeightedPrefetch()
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        using EdgeShard shard = EdgeShard.Create(TestHelpers.TempDir(), TestHelpers.FourDimDotConfig());
        Point first = TestHelpers.FourDimPoint(17, 1, 0, 0, 0);
        Point second = TestHelpers.FourDimPoint(23, 0, 1, 0, 0);
        shard.Update(UpdateOperation.UpsertPoints([first, second]));

        PointId Winner(float a, float b) => shard.Query(new()
        {
            Limit = 1,
            Query = ScoringQuery.CreateFusion(Fusion.Dbsf([a, b])),
            Prefetches =
            [
                new() { Limit = 2, Query = ScoringQuery.CreateVector(Query.Nearest(NamedVector.Dense([1, 0, 0, 0]))) },
                new() { Limit = 2, Query = ScoringQuery.CreateVector(Query.Nearest(NamedVector.Dense([0, 1, 0, 0]))) },
            ],
        }).Single().Id;

        Assert.Equal(first.Id, Winner(3, 1));
        Assert.Equal(second.Id, Winner(1, 3));
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void DbsfValidate_NonFiniteWeight_RejectsQuery(float weight)
    {
        ScoringQuery query = ScoringQuery.CreateFusion(Fusion.Dbsf([1, weight]));
        Assert.Throws<EdgeInvalidArgumentException>(query.Validate);
    }

    [Fact]
    public void Query_MaxSparseDims_KeepsLargestAbsoluteQueryWeight()
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        EdgeConfig config = new()
        {
            SparseVectorData = new Dictionary<string, SparseVectorDataConfig> { ["terms"] = new() },
        };
        using EdgeShard shard = EdgeShard.Create(TestHelpers.TempDir(), config);

        static NamedVector Terms(float x, float y) =>
            NamedVector.Sparse(new() { Indices = [4, 9], Values = [x, y] });

        static Point Document(ulong id, float x, float y) => new()
        {
            Id = PointId.FromNumber(id),
            Vector = Vector.Named(new Dictionary<string, NamedVector> { ["terms"] = Terms(x, y) }),
        };

        Point first = Document(31, 12, -1);
        Point second = Document(37, 1, -2);
        shard.Update(UpdateOperation.UpsertPoints([first, second]));
        QueryRequest request = new()
        {
            Limit = 1,
            Query = ScoringQuery.CreateVector(Query.Nearest(Terms(2, -5), "terms")),
        };

        Assert.Equal(first.Id, Assert.Single(shard.Query(request)).Id);
        Assert.Equal(second.Id, Assert.Single(shard.Query(request with { Params = new() { MaxSparseDims = 1 } })).Id);
    }

    [Fact]
    public void PrefetchValidate_ZeroSparseDimensions_RejectsNestedRequest()
    {
        QueryRequest request = new()
        {
            Limit = 3,
            Prefetches = [new() { Limit = 8, Params = new() { MaxSparseDims = 0 } }],
        };
        Assert.Throws<EdgeInvalidArgumentException>(request.Validate);
    }

    [Fact]
    public void SearchValidate_ExactWithSparseTruncation_RejectsConflictingOptions()
    {
        SearchRequest request = new()
        {
            Limit = 3,
            Query = Query.Nearest(NamedVector.Sparse(new() { Indices = [4], Values = [2] }), "terms"),
            Params = new() { MaxSparseDims = 1, Exact = true },
        };
        Assert.Throws<EdgeInvalidArgumentException>(request.Validate);
    }

    [Theory]
    [InlineData(IndexingAlgorithm.Auto, IndexingEffort.Low)]
    [InlineData(IndexingAlgorithm.Hnsw, IndexingEffort.Medium)]
    [InlineData(IndexingAlgorithm.Auto, IndexingEffort.High)]
    [InlineData(IndexingAlgorithm.Hnsw, IndexingEffort.XHigh)]
    public void SetVectorHnswConfig_GraphOptions_PersistAcrossReload(IndexingAlgorithm algorithm, IndexingEffort effort)
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        string path = TestHelpers.TempDir();
        HnswIndexConfig options = new() { IndexingAlgorithm = algorithm, IndexingEffort = effort };
        using (EdgeShard shard = EdgeShard.Create(path, TestHelpers.FourDimDotConfig()))
        {
            shard.SetVectorHnswConfig(string.Empty, options);
        }

        using EdgeShard reopened = EdgeShard.Load(path);
        HnswIndexConfig? actual = reopened.GetConfig().VectorData[string.Empty].HnswConfig;
        Assert.NotNull(actual);
        Assert.Equal(algorithm, actual.IndexingAlgorithm);
        Assert.Equal(effort, actual.IndexingEffort);
    }
}
