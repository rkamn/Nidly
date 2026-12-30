namespace Nidly.Models
{
    public sealed record TicketBooking(
        int Id,
        string MovieName,
        string CustomerName,
        string? CustomerMobileNumber,
        int TicketCount,
        decimal TicketPrice,
        decimal Subtotal,
        decimal Discount,
        decimal Total,
        string? CouponCode,
        DateTime CreatedAtUtc);
}
