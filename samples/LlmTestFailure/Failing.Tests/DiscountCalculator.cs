namespace Sample.LlmTestFailure.Tests;

internal static class DiscountCalculator
{
    internal static decimal Apply(decimal price, int discountPercent)
        => price * (1 - discountPercent / 100);
}
