namespace Qdrant.Edge;

/// <summary>Graph construction effort. Higher levels favor recall over build speed.</summary>
public enum IndexingEffort
{
    /// <summary>Fastest build.</summary>
    Low,

    /// <summary>Default effort.</summary>
    Medium,

    /// <summary>Higher recall.</summary>
    High,

    /// <summary>Highest effort.</summary>
    XHigh,
}
