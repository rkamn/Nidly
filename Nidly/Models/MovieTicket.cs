using System.Text.RegularExpressions;

namespace Nidly.Models
{
    public sealed record MovieTicket(
        TicketBooking Booking,
        Showtime Showtime,
        IReadOnlyList<string> SeatNumbers,
        string TicketCode,
        int TicketNumber,
        string? PaymentId,
        DateTime PaidAtUtc)
    {
        private static readonly Regex FilenameSeparatorRegex = new(@"[^\p{L}\p{Nd}]+", RegexOptions.CultureInvariant);

        public string FileNameStem
        {
            get
            {
                var mobileNumber = new string((Booking.CustomerMobileNumber ?? string.Empty)
                    .Where(char.IsDigit)
                    .ToArray());
                var movieName = FilenameSeparatorRegex.Replace(Booking.MovieName, "-").Trim('-');
                return $"{mobileNumber}-{movieName}-ticket-{TicketNumber:D8}";
            }
        }
    }
}
