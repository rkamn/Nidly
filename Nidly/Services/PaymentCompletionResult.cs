namespace Nidly.Services
{
    public sealed record PaymentCompletionResult(string? TicketCode, string? ErrorMessage)
    {
        public bool Succeeded => TicketCode is not null;
    }
}
