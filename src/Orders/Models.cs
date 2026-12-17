namespace Orders;
public record CreateOrder(string Sku, int Quantity);
public record OrderView(Guid Id, string Sku, int Quantity, string Status);
public record OrderCreated(Guid Id, string Sku, int Quantity);
public static class OrderRules
{
    public static string? Validate(CreateOrder input, string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 100) return "Idempotency-Key is required (max 100 characters)";
        if (string.IsNullOrWhiteSpace(input.Sku) || input.Sku.Length > 100) return "SKU is required (max 100 characters)";
        if (input.Quantity is < 1 or > 10000) return "Quantity must be between 1 and 10000";
        return null;
    }
}
