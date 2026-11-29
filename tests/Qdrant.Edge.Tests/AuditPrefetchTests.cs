namespace Qdrant.Edge.Tests;

/// <summary>Prefetch validation uses the engine's 64-stage limit.</summary>
public sealed class AuditPrefetchTests
{
    private static Prefetch Chain(int count)
    {
        Prefetch inner = new() { Limit = 10 };
        for (int i = 1; i < count; i++)
        {
            inner = new Prefetch { Limit = 10, Prefetches = [inner] };
        }

        return inner;
    }

    [Fact]
    public void PrefetchValidate_SixtyFourStages_PassValidation()
    {
        QueryRequest request = new() { Limit = 10, Prefetches = [Chain(64)] };
        request.Validate();
    }

    [Fact]
    public void PrefetchValidate_SixtyFiveStages_ThrowInvalidArgument()
    {
        QueryRequest request = new() { Limit = 10, Prefetches = [Chain(65)] };
        Assert.Throws<EdgeInvalidArgumentException>(request.Validate);
    }
}
