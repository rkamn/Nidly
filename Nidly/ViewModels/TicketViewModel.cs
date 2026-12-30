using Nidly.Models;

namespace Nidly.ViewModels
{
    public sealed record TicketViewModel(
        MovieTicket Ticket,
        string TicketUrl,
        string QrCodeDataUri);
}
