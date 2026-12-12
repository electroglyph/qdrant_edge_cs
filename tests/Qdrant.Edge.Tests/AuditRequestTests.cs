namespace Qdrant.Edge.Tests;

public sealed class AuditRequestTests
{
    [Fact]
    public void FilterValidate_CyclicMustClause_RejectsExcessiveDepth()
    {
        List<Condition> conditions = [];
        Filter filter = new() { Must = conditions };
        conditions.Add(Condition.NestedFilter(filter));

        Assert.Throws<EdgeInvalidArgumentException>(filter.Validate);
    }

    [Fact]
    public void FilterDepth_CyclicNestedClause_RejectsExcessiveDepth()
    {
        List<Condition> conditions = [];
        Filter filter = new() { Should = conditions };
        conditions.Add(Condition.Nested("items", filter));

        Assert.Throws<EdgeInvalidArgumentException>(() => filter.Depth());
    }

    [Fact]
    public void FormulaValidate_CyclicSum_RejectsExcessiveDepth()
    {
        List<Expression> terms = [];
        Expression sum = Expression.Sum(terms);
        terms.Add(sum);

        Assert.Throws<EdgeInvalidArgumentException>(sum.Validate);
    }

    [Fact]
    public void FormulaValidate_RepeatedSubtree_CountsEachOccurrence()
    {
        Expression half = new SumExpression([.. Enumerable.Repeat(Expression.Constant(7), (int)EdgeValidation.MaxFormulaNodes / 2)]);
        Expression sum = new SumExpression([half, half]);

        Assert.Throws<EdgeInvalidArgumentException>(sum.Validate);
    }

    [Fact]
    public void FormulaValidate_NestedFilter_SharesDepthLimitWithOperators()
    {
        Filter filter = new();
        for (int i = 2; i < EdgeValidation.MaxQueryNestingDepth; i++)
        {
            filter = new() { Must = [Condition.NestedFilter(filter)] };
        }

        Expression expression = new ConditionExpression(Condition.NestedFilter(filter));
        expression.Validate();
        Assert.Throws<EdgeInvalidArgumentException>(new AbsExpression(expression).Validate);
    }

    [Fact]
    public void FormulaNegate_MaximumUnsignedChildDepth_RejectsOverflow()
    {
        Expression child = Expression.Constant(7) with { Depth = uint.MaxValue };
        Assert.Throws<EdgeInvalidArgumentException>(() => Expression.Negate(child));
    }

    [Fact]
    public void SparseVectorValidate_NonAdjacentRepeatedIndex_RejectsVector()
    {
        SparseVector vector = new() { Indices = [9, 4, 9], Values = [3, 5, 7] };
        Assert.Throws<EdgeInvalidArgumentException>(vector.Validate);
    }

    [Fact]
    public void SparseVectorValidate_UnsortedDistinctIndices_AcceptsVector()
    {
        SparseVector vector = new() { Indices = [9, 4, 8], Values = [3, 5, 7] };
        vector.Validate();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void FilterValidate_NonFiniteNumericBound_RejectsRange(int bound)
    {
        RangeFloat range = bound switch
        {
            0 => new() { Gt = double.NegativeInfinity },
            1 => new() { Gte = double.NaN },
            2 => new() { Lt = double.PositiveInfinity },
            _ => new() { Lte = double.NaN },
        };
        Filter filter = new() { Must = [Condition.Field(new() { Key = "rating", Range = range })] };

        Assert.Throws<EdgeInvalidArgumentException>(filter.Validate);
    }

    [Fact]
    public void ScrollValidate_NonFiniteStartFrom_RejectsCursor()
    {
        ScrollRequest request = new() { OrderBy = new() { Key = "price", StartFrom = new FloatStartFrom(double.PositiveInfinity) } };
        Assert.Throws<ArgumentException>(request.Validate);
    }

    [Fact]
    public void ScrollValidate_PointOffsetWithFieldOrdering_RejectsIncompatiblePagination()
    {
        ScrollRequest request = new() { OrderBy = new() { Key = "price" }, Offset = PointId.FromNumber(27) };
        Assert.Throws<EdgeInvalidArgumentException>(request.Validate);
    }
}
