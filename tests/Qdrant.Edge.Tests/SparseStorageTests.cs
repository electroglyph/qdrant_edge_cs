namespace Qdrant.Edge.Tests;

public sealed class SparseStorageTests
{
    [Theory]
    [InlineData(VectorStorageDatatype.Turbo4)]
    [InlineData(VectorStorageDatatype.Turbo8)]
    [InlineData(VectorStorageDatatype.Turbo16)]
    public void SparseFieldsRejectTurboStorage(VectorStorageDatatype datatype)
    {
        EdgeConfig config = new()
        {
            SparseVectorData = new Dictionary<string, SparseVectorDataConfig>
            {
                ["terms"] = new() { Datatype = datatype },
            },
        };

        Assert.Throws<EdgeInvalidArgumentException>(config.Validate);
    }
}
