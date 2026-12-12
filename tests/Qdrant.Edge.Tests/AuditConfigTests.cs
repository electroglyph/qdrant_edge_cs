namespace Qdrant.Edge.Tests;

public sealed class AuditConfigTests
{
    private static VectorDataConfig Dense => new() { Size = 8, Distance = Distance.Dot };

    [Fact]
    public void VectorDataValidate_UnnamedVectorWithHnsw_AcceptsDefaultName()
    {
        VectorDataConfig field = Dense with { HnswConfig = new() };
        field.Validate(string.Empty);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(0.49f)]
    [InlineData(1.01f)]
    public void EdgeConfigValidate_InvalidScalarQuantile_RejectsField(float value)
    {
        VectorDataConfig field = Dense with
        {
            QuantizationConfig = QuantizationConfig.Scalar(new() { Type = ScalarType.Int8, Quantile = value }),
        };
        EdgeConfig config = new() { VectorData = new Dictionary<string, VectorDataConfig> { ["image"] = field } };

        Assert.Throws<EdgeInvalidArgumentException>(config.Validate);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void VectorDataValidate_ValidScalarQuantile_AcceptsField(float? value)
    {
        VectorDataConfig field = Dense with
        {
            QuantizationConfig = QuantizationConfig.Scalar(new() { Type = ScalarType.Int8, Quantile = value }),
        };
        field.Validate("image");
    }

    [Fact]
    public void VectorDataValidate_MissingQuantizationParameters_RejectsField()
    {
        VectorDataConfig field = Dense with { QuantizationConfig = QuantizationConfig.Binary(null!) };
        Assert.Throws<EdgeInvalidArgumentException>(() => field.Validate("image"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EdgeConfigValidate_MissingVectorMap_RejectsNull(bool dense)
    {
        EdgeConfig config = dense ? new() { VectorData = null! } : TestHelpers.FourDimDotConfig() with { SparseVectorData = null! };
        Assert.Throws<ArgumentNullException>(config.Validate);
    }

    [Fact]
    public void EdgeConfigValidate_MissingSparseFieldSettings_RejectsNull()
    {
        EdgeConfig config = new()
        {
            SparseVectorData = new Dictionary<string, SparseVectorDataConfig> { ["tags"] = null! },
        };
        Assert.Throws<ArgumentNullException>(config.Validate);
    }

    [Fact]
    public void EdgeConfigValidate_SameNameForDenseAndSparse_RejectsConflict()
    {
        EdgeConfig config = new()
        {
            VectorData = new Dictionary<string, VectorDataConfig> { ["tags"] = Dense },
            SparseVectorData = new Dictionary<string, SparseVectorDataConfig> { ["tags"] = new() },
        };
        Assert.Throws<EdgeInvalidArgumentException>(config.Validate);
    }

    [Fact]
    public void EdgeConfigValidate_FieldNamesDifferOnlyByCase_UsesEngineComparison()
    {
        EdgeConfig config = new()
        {
            VectorData = new Dictionary<string, VectorDataConfig>(StringComparer.OrdinalIgnoreCase) { ["Tags"] = Dense },
            SparseVectorData = new Dictionary<string, SparseVectorDataConfig> { ["tags"] = new() },
        };
        config.Validate();
    }
}
