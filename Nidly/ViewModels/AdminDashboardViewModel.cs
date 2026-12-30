namespace Nidly.ViewModels
{
    public sealed record AdminDashboardViewModel(
        int CustomerCount,
        int ActiveCounterCount,
        int AuditoriumCount,
        int ActiveTicketCount,
        decimal AmountReceived);
}
