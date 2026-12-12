namespace Qdrant.Edge;

/// <summary>Algorithm used to build the vector index graph.</summary>
public enum IndexingAlgorithm
{
    /// <summary>Use PiPNN for supported large segments and HNSW otherwise.</summary>
    Auto,

    /// <summary>Build the graph by inserting points one at a time.</summary>
    Hnsw,
}
