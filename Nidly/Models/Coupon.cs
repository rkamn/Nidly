namespace Nidly.Models
{
    public sealed record Coupon(string Code, decimal DiscountPercent, DateOnly ValidThrough, bool IsActive);
}
