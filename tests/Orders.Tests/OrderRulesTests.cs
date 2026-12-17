using Orders;
using Xunit;
public class OrderRulesTests
{
    [Theory]
    [InlineData(0)] [InlineData(-1)] [InlineData(10001)]
    public void RejectsInvalidQuantity(int quantity) => Assert.NotNull(OrderRules.Validate(new("SKU",quantity),"request-1"));
    [Fact] public void RequiresIdempotencyKey() => Assert.NotNull(OrderRules.Validate(new("SKU",1),""));
    [Fact] public void AcceptsValidOrder() => Assert.Null(OrderRules.Validate(new("SKU",10),"request-1"));
}
