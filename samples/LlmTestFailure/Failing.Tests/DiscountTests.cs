using Xunit;

namespace Sample.LlmTestFailure.Tests;

public sealed class DiscountTests
{
    [Fact]
    public void No_discount_preserves_the_price()
    {
        Assert.Equal(100m, DiscountCalculator.Apply(100m, 0));
    }

    // The sample script opts into this intentional failure with --explicit on.
    [Fact(Explicit = true)]
    public void Ten_percent_discount_reduces_the_price()
    {
        Assert.Equal(90m, DiscountCalculator.Apply(100m, 10));
    }
}
