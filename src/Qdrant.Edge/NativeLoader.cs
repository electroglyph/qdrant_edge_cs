namespace Qdrant.Edge;

/// <summary>
/// Resolves and loads the native <c>qdrant_edge</c> library per RID.
/// </summary>
public static class NativeLoader
{
    private static readonly Lock Sync = new();
    private static bool _resolverRegistered;
    private static bool _loadAttempted;
    private static nint _libraryHandle;

    /// <summary>Whether the native library was loaded successfully.</summary>
    public static bool IsAvailable
    {
        get
        {
            EnsureLoaded();
            return _libraryHandle != nint.Zero;
        }
    }

    /// <summary>Version of the corresponding C ABI bridge.</summary>
    public const string ExpectedVersion = "0.16.0";

    internal static void EnsureLoaded()
    {
        lock (Sync)
        {
            if (!_resolverRegistered)
            {
                NativeLibrary.SetDllImportResolver(
                    typeof(NativeLoader).Assembly,
                    static (name, assembly, path) =>
                    {
                        if (name is not NativeMethods.LibraryName)
                        {
                            return nint.Zero;
                        }

                        EnsureLoaded();
                        return _libraryHandle;
                    });
                _resolverRegistered = true;
            }

            if (_loadAttempted)
            {
                return;
            }

            _loadAttempted = true;
            _libraryHandle = ResolveRidLibrary();
        }
    }

    private static nint ResolveRidLibrary()
    {
        string rid = GetRid();
        string fileName = OperatingSystem.IsWindows() ? "qdrant_edge.dll"
            : OperatingSystem.IsMacOS() ? "libqdrant_edge.dylib"
            : "libqdrant_edge.so";
        string relativePath = Path.Combine("runtimes", rid, "native", fileName);
        foreach (string baseDirectory in NativeSearchDirectories(
            Path.GetDirectoryName(typeof(NativeLoader).Assembly.Location),
            AppContext.BaseDirectory))
        {
            if (NativeLibrary.TryLoad(Path.Combine(baseDirectory, relativePath), out nint handle)
                || NativeLibrary.TryLoad(Path.Combine(baseDirectory, fileName), out handle))
            {
                return handle;
            }
        }

        return nint.Zero;
    }

    /// <summary>
    /// Directories that can hold this assembly's <c>runtimes/</c> assets, in
    /// probe order. The assembly directory comes first because a library loaded
    /// into another host process (a plugin) keeps its assets beside its own dll,
    /// while <see cref="AppContext.BaseDirectory"/> is the host's directory.
    /// The base directory remains as the fallback for applications and for
    /// single-file bundles, where the assembly has no location on disk.
    /// </summary>
    internal static string[] NativeSearchDirectories(string? assemblyDirectory, string baseDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(baseDirectory);
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return string.IsNullOrEmpty(assemblyDirectory) || string.Equals(assemblyDirectory, baseDirectory, comparison)
            ? [baseDirectory]
            : [assemblyDirectory, baseDirectory];
    }

    private static string GetRid() => RuntimeInformation.ProcessArchitecture switch
    {
        Architecture.X64 when OperatingSystem.IsWindows() => "win-x64",
        Architecture.Arm64 when OperatingSystem.IsWindows() => "win-arm64",
        Architecture.X64 when OperatingSystem.IsMacOS() => "osx-x64",
        Architecture.Arm64 when OperatingSystem.IsMacOS() => "osx-arm64",
        Architecture.X64 => "linux-x64",
        Architecture.Arm64 => "linux-arm64",
        _ => "linux-x64",
    };
}
