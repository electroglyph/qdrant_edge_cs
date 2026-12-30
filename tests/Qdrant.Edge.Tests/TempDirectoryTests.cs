namespace Qdrant.Edge.Tests;

public sealed class TempDirectoryTests
{
    [Fact]
    public void Dispose_RemovesAllTemporaryDirectoriesWithNestedFiles()
    {
        string first;
        string second;
        using (TestWithTempDirectories test = new())
        {
            first = test.TempDir();
            second = test.TempDir();
            DirectoryInfo nested = Directory.CreateDirectory(Path.Combine(first, "nested"));
            File.WriteAllText(Path.Combine(nested.FullName, "data"), "sample");
            Assert.NotEqual(first, second);
        }

        Assert.False(Directory.Exists(first));
        Assert.False(Directory.Exists(second));
    }

    [Fact]
    public void Dispose_PreservesAnotherTestsDirectory()
    {
        using TestWithTempDirectories other = new();
        string directory = other.TempDir();
        using (TestWithTempDirectories test = new())
        {
            test.TempDir();
        }

        Assert.True(Directory.Exists(directory));
    }
}
