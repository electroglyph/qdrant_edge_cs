using System.Formats.Tar;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Qdrant.Edge.Tests;

public sealed class AuditLifecycleNativeTests
{
    [Fact]
    public void Dispose_RemovesTheHandleFromTheNativeRegistry()
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        using EdgeShard shard = EdgeShard.Create(TestHelpers.TempDir(), TestHelpers.FourDimDotConfig());
        FieldInfo field = typeof(EdgeShard).GetField("_handle", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Shard handle field is missing");
        EdgeShardHandle handle = Assert.IsType<EdgeShardHandle>(field.GetValue(shard));
        nint nativeHandle = handle.DangerousGetHandle();

        shard.Dispose();

        Assert.Equal(QdrantEdgeStatus.ShardClosed, NativeMethods.qdrant_edge_shard_destroy(nativeHandle));
    }

    [Fact]
    public async Task UpdateFromSnapshot_ConcurrentNativeCountsSeeOnlyCompleteShardStates()
    {
        if (!NativeLoader.IsAvailable)
        {
            return;
        }

        EdgeConfig config = TestHelpers.FourDimDotConfig() with { WalEnabled = false };
        string source = TestHelpers.TempDir();
        using (EdgeShard seed = EdgeShard.Create(source, config))
        {
            seed.Update(UpdateOperation.UpsertPoints(
            [
                TestHelpers.FourDimPoint(11, 1f, 0f, 0f, 0f),
                TestHelpers.FourDimPoint(12, 1f, 0f, 0f, 0f),
            ]));
        }

        string archive = Path.Combine(TestHelpers.TempDir(), "replacement.tar");
        TarFile.CreateFromDirectory(source, archive, includeBaseDirectory: false);
        string configJson = JsonSerializer.Serialize(config, EdgeJsonContext.Deep.EdgeConfig);
        string request = JsonSerializer.Serialize(new SnapshotRequest(archive, null), EdgeJsonContext.Deep.SnapshotRequest);
        QdrantEdgeStatus status = NativeMethods.qdrant_edge_shard_create(TestHelpers.TempDir(), configJson, out nint handle);
        using EdgeShardHandle ownedHandle = new(handle);
        Assert.Equal(QdrantEdgeStatus.Ok, status);
        Assert.Equal(0ul, Count(handle));

        TaskCompletionSource readerStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task writer = Task.Run(async () =>
        {
            await readerStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Call(handle, "update_from_snapshot", request);
        });
        async Task ObserveCounts()
        {
            readerStarted.SetResult();
            foreach (int _ in Enumerable.Range(0, 64))
            {
                Assert.Contains(Count(handle), new ulong[] { 0, 2 });
                await Task.Yield();
            }
        }

        await Task.WhenAll(writer, ObserveCounts());
        Assert.Equal(2ul, Count(handle));
    }

    private static ulong Count(nint handle) =>
        JsonSerializer.Deserialize(Call(handle, "count", "{}"), EdgeJsonContext.Deep.UInt64);

    private static string Call(nint handle, string method, string request)
    {
        QdrantEdgeStatus status = NativeMethods.qdrant_edge_call(handle, method, request, out nint response);
        try
        {
            string? error = Marshal.PtrToStringUTF8(NativeMethods.qdrant_edge_last_error());
            Assert.True(status is QdrantEdgeStatus.Ok, $"{method} returned {status}: {error}");
            return Marshal.PtrToStringUTF8(response) ?? string.Empty;
        }
        finally
        {
            NativeMethods.qdrant_edge_free_string(response);
        }
    }
}
