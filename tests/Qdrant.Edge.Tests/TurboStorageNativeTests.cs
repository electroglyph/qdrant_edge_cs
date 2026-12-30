using System.Text.Json;

namespace Qdrant.Edge.Tests;

public sealed class TurboStorageNativeTests : TestWithTempDirectories
{
    public static TheoryData<VectorStorageDatatype> StorageTypes => [.. Enum.GetValues<VectorStorageDatatype>()];

    [Theory]
    [MemberData(nameof(StorageTypes))]
    public void Create_PersistsRequestedStorageTypeInEngineConfig(VectorStorageDatatype datatype)
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        string path = TempDir();
        using EdgeShard shard = EdgeShard.Create(path, StorageConfig(datatype) with { WalEnabled = false });
        using JsonDocument config = JsonDocument.Parse(File.ReadAllText(Path.Combine(path, "edge_config.json")));
        string? stored = config.RootElement.GetProperty("vectors").GetProperty("").GetProperty("datatype").GetString();

        Assert.Equal(datatype.ToString(), stored, ignoreCase: true);
    }

    [Theory]
    [InlineData(VectorStorageDatatype.Turbo1)]
    [InlineData(VectorStorageDatatype.Turbo2)]
    public void Create_TurboStorage_PreservesDatatypeAcrossReload(VectorStorageDatatype datatype)
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        string path = CreatePopulatedShard(datatype);
        using EdgeShard reloaded = EdgeShard.Load(path);
        Assert.Equal(datatype, reloaded.GetConfig().VectorData[""].Datatype);
    }

    [Theory]
    [InlineData(VectorStorageDatatype.Turbo1)]
    [InlineData(VectorStorageDatatype.Turbo2)]
    public void Query_TurboStorage_ReturnsNearestPointAfterReload(VectorStorageDatatype datatype)
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        using EdgeShard shard = EdgeShard.Load(CreatePopulatedShard(datatype));
        ScoredPoint hit = Assert.Single(shard.Query(new()
        {
            Limit = 1,
            Query = ScoringQuery.CreateVector(Query.Nearest(NamedVector.Dense([1, 2, 3, 4]))),
        }));

        Assert.Equal(PointId.FromNumber(17), hit.Id);
    }

    private static EdgeConfig StorageConfig(VectorStorageDatatype datatype) => new()
    {
        VectorData = new Dictionary<string, VectorDataConfig>
        {
            [""] = new() { Size = 4, Distance = Distance.Dot, Datatype = datatype },
        },
    };

    private string CreatePopulatedShard(VectorStorageDatatype datatype)
    {
        string path = TempDir();
        using (EdgeShard shard = EdgeShard.Create(path, StorageConfig(datatype)))
        {
            shard.Update(UpdateOperation.UpsertPoints(
            [
                TestHelpers.FourDimPoint(23, -1, -2, -3, -4),
                TestHelpers.FourDimPoint(17, 1, 2, 3, 4),
            ]));
            shard.Flush();
        }

        return path;
    }

    [Theory]
    [InlineData(VectorStorageDatatype.Turbo1)]
    [InlineData(VectorStorageDatatype.Turbo2)]
    public void CreateDenseVector_TurboStorage_AppliesToNamedField(VectorStorageDatatype datatype)
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        using EdgeShard shard = EdgeShard.Create(TempDir(), TestHelpers.FourDimDotConfig());
        shard.Update(UpdateOperation.CreateDenseVector("image", 32, Distance.Cosine, datatype: datatype));
        Assert.Equal(datatype, shard.GetConfig().VectorData["image"].Datatype);
    }
}
