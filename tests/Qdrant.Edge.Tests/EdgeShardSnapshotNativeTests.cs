using System.Formats.Tar;

namespace Qdrant.Edge.Tests;

/// <summary>Snapshot recovery tests over the native engine.</summary>
public sealed class EdgeShardSnapshotNativeTests
{
    [Fact]
    public void UpdateFromSnapshot_FullArchiveWithDifferentVectorSize_UsesSnapshotConfig()
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        string source = TestHelpers.TempDir();
        EdgeConfig snapshotConfig = new()
        {
            VectorData = new Dictionary<string, VectorDataConfig>
            {
                [""] = new() { Size = 3, Distance = Distance.Dot },
            },
            WalEnabled = false,
        };
        using (EdgeShard seed = EdgeShard.Create(source, snapshotConfig))
        {
            seed.Update(UpdateOperation.UpsertPoints(
                [new() { Id = PointId.FromNumber(11), Vector = Vector.Single([1f, 2f, 3f]) }]));
        }

        string tar = Path.Combine(TestHelpers.TempDir(), "full.tar");
        TarFile.CreateFromDirectory(source, tar, includeBaseDirectory: false);
        using EdgeShard shard = SeedThree(out string target);

        shard.UpdateFromSnapshot(tar);
        shard.Unload();

        using EdgeShard restored = EdgeShard.Load(target);
        ScoredPoint hit = Assert.Single(restored.Query(new QueryRequest
        {
            Limit = 10,
            Query = ScoringQuery.CreateVector(Query.Nearest(NamedVector.Dense([1f, 2f, 3f]))),
        }));
        Assert.Equal(PointId.FromNumber(11), hit.Id);
    }

    [Fact]
    public void UpdateFromSnapshot_LoadFailureAfterReplacement_ClosesOriginalShard()
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        string source = TestHelpers.TempDir();
        Directory.CreateDirectory(Path.Combine(source, "segments"));
        string tar = Path.Combine(TestHelpers.TempDir(), "missing-shard-data.tar");
        TarFile.CreateFromDirectory(source, tar, includeBaseDirectory: false);
        using EdgeShard shard = SeedThree(out _);

        Assert.Throws<EdgeOperationException>(() => shard.UpdateFromSnapshot(tar));

        Assert.False(shard.IsLoaded);
        Assert.Throws<ShardClosedException>(() => shard.Count(new CountRequest()));
    }

    [Fact]
    public void UpdateFromSnapshot_MissingPath_ErrorsAndKeepsPoints()
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        using EdgeShard shard = SeedThree(out _);
        Assert.Throws<EdgeOperationException>(() =>
            shard.UpdateFromSnapshot(Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}")));
        Assert.Equal(3ul, shard.Count(new CountRequest()));
    }

    [Fact]
    public void UpdateFromSnapshot_CorruptArchive_ErrorsAndKeepsPoints()
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        using EdgeShard shard = SeedThree(out _);
        string garbage = Path.Combine(Path.GetTempPath(), $"qdrant-edge-garbage-{Guid.NewGuid():N}");
        File.WriteAllText(garbage, "not a snapshot");
        try
        {
            Assert.Throws<EdgeOperationException>(() => shard.UpdateFromSnapshot(garbage));
            Assert.Equal(3ul, shard.Count(new CountRequest()));
        }
        finally
        {
            File.Delete(garbage);
        }
    }

    [Fact]
    public void UnpackSnapshot_FullArchive_RestoresReadablePoints()
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        Point point = TestHelpers.FourDimPoint(17, 3f, 2f, 1f, 0f);
        string source = TestHelpers.TempDir();
        using (EdgeShard seed = EdgeShard.Create(source, TestHelpers.FourDimDotConfig()))
        {
            seed.Update(UpdateOperation.UpsertPoints([point]));
        }

        string archive = Path.Combine(TestHelpers.TempDir(), "points.tar");
        TarFile.CreateFromDirectory(source, archive, includeBaseDirectory: false);
        string target = Path.Combine(TestHelpers.TempDir(), "restored");
        EdgeShard.UnpackSnapshot(archive, target);

        using EdgeShard restored = EdgeShard.Load(target);
        Assert.Equal(point.Id, Assert.Single(restored.Scroll(new()).Records).Id);
    }

    [Fact]
    public void UnpackSnapshot_MissingPath_Errors()
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        Assert.Throws<EdgeOperationException>(() => EdgeShard.UnpackSnapshot(
            Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}"),
            TestHelpers.TempDir()));
    }

    private static EdgeShard SeedThree(out string dir)
    {
        dir = TestHelpers.TempDir();
        EdgeShard shard = EdgeShard.Create(dir, TestHelpers.FourDimDotConfig());
        try
        {
            shard.Update(UpdateOperation.UpsertPoints(
            [
                TestHelpers.FourDimPoint(1, 1f, 2f, 3f, 4f),
                TestHelpers.FourDimPoint(2, 2f, 3f, 4f, 5f),
                TestHelpers.FourDimPoint(3, 3f, 4f, 5f, 6f),
            ]));
            return shard;
        }
        catch
        {
            shard.Dispose();
            throw;
        }
    }
}
