namespace Nidly.Models
{
    public sealed record TicketCheckout(
        TicketBooking Booking,
        Showtime Showtime,
        IReadOnlyList<string> SeatNumbers,
        string TicketCode,
        string RazorpayOrderId,
        DateTime HoldExpiresAtUtc);
}
