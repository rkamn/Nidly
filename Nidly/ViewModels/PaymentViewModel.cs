using Nidly.Models;

namespace Nidly.ViewModels
{
    public sealed record PaymentViewModel(TicketCheckout Checkout, string RazorpayKeyId);
}
