namespace Nidly.Models
{
    public sealed record CustomerTicketSummary(
        string TicketCode,
        int TicketNumber,
        string MovieName,
        DateTime StartsAtUtc,
        string ScreenName,
        string Seats,
        decimal Total,
        string Status,
        bool CanCancel);
}
