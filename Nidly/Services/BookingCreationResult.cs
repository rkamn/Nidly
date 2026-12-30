using Nidly.Models;

namespace Nidly.Services
{
    public sealed record BookingCreationResult(
        TicketBooking? Booking,
        string? ErrorField = null,
        string? ErrorMessage = null)
    {
        public bool Succeeded => Booking is not null;

        public Showtime? Showtime { get; init; }

        public IReadOnlyList<string> SeatNumbers { get; init; } = Array.Empty<string>();

        public string? TicketCode { get; init; }

        public DateTime? HoldExpiresAtUtc { get; init; }
    }
}
