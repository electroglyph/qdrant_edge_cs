namespace Qdrant.Edge.Tests;

public sealed class SparseStorageTests
{
    [Theory]
    [InlineData(VectorStorageDatatype.Turbo1)]
    [InlineData(VectorStorageDatatype.Turbo2)]
    [InlineData(VectorStorageDatatype.Turbo4)]
    [InlineData(VectorStorageDatatype.Turbo8)]
    [InlineData(VectorStorageDatatype.Turbo16)]
    public void Validate_SparseField_RejectsTurboStorage(VectorStorageDatatype datatype)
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

    [Theory]
    [InlineData(VectorStorageDatatype.Turbo1)]
    [InlineData(VectorStorageDatatype.Turbo2)]
    [InlineData(VectorStorageDatatype.Turbo4)]
    [InlineData(VectorStorageDatatype.Turbo8)]
    [InlineData(VectorStorageDatatype.Turbo16)]
    public void CreateSparseVector_TurboStorage_RejectsField(VectorStorageDatatype datatype) =>
        Assert.Throws<EdgeInvalidArgumentException>(() => UpdateOperation.CreateSparseVector("terms", datatype: datatype));

    [Fact]
    public void CreateSparseVector_UnknownStorage_RejectsField() =>
        Assert.Throws<EdgeInvalidArgumentException>(() =>
            UpdateOperation.CreateSparseVector("terms", datatype: (VectorStorageDatatype)int.MaxValue));

    [Theory]
    [InlineData(null)]
    [InlineData(VectorStorageDatatype.Float32)]
    [InlineData(VectorStorageDatatype.Float16)]
    [InlineData(VectorStorageDatatype.Uint8)]
    public void CreateSparseVector_SupportedStorage_PreservesDatatype(VectorStorageDatatype? datatype)
    {
        UpdateOperation operation = UpdateOperation.CreateSparseVector("terms", datatype: datatype);
        operation.Validate();
        Assert.Equal(datatype, Assert.IsType<CreateSparseVectorOperation>(operation).Datatype);
    }

    [Theory]
    [InlineData(VectorStorageDatatype.Turbo1)]
    [InlineData(VectorStorageDatatype.Turbo2)]
    public void Validate_DirectSparseVectorOperation_RejectsTurboStorage(VectorStorageDatatype datatype)
    {
        CreateSparseVectorOperation operation = new("terms", null, datatype);
        Assert.Throws<EdgeInvalidArgumentException>(operation.Validate);
    }
}
