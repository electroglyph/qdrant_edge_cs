namespace Qdrant.Edge.Tests;

/// <summary>xUnit disposes each test instance after its shard handles have closed.</summary>
public class TestWithTempDirectories : IDisposable
{
    private readonly Lazy<DirectoryInfo> _root = new(static () => Directory.CreateTempSubdirectory("qdrant-edge-"));
    private int _nextDirectory;

    internal TestWithTempDirectories() { }

    internal string TempDir() =>
        _root.Value.CreateSubdirectory($"dir-{Interlocked.Increment(ref _nextDirectory)}").FullName;

    void IDisposable.Dispose()
    {
        if (_root.IsValueCreated)
        {
            _root.Value.Delete(recursive: true);
        }
    }
}
