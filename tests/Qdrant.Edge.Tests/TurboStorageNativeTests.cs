namespace Qdrant.Edge.Tests;

public sealed class TurboStorageNativeTests : TestWithTempDirectories
{
    [Theory]
    [InlineData(VectorStorageDatatype.Turbo1)]
    [InlineData(VectorStorageDatatype.Turbo2)]
    public void Create_TurboStorage_PreservesDatatypeAcrossReload(VectorStorageDatatype datatype)
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        string path = TempDir();
        EdgeConfig config = new()
        {
            VectorData = new Dictionary<string, VectorDataConfig>
            {
                [""] = new() { Size = 4, Distance = Distance.Dot, Datatype = datatype },
            },
        };
        using (EdgeShard shard = EdgeShard.Create(path, config))
        {
            shard.Update(UpdateOperation.UpsertPoints([TestHelpers.FourDimPoint(17, 1, 2, 3, 4)]));
            shard.Flush();
        }

        using EdgeShard reloaded = EdgeShard.Load(path);
        Assert.Equal(datatype, reloaded.GetConfig().VectorData[""].Datatype);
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
