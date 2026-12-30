namespace Nidly.ViewModels
{
    public sealed record CounterManagementViewModel(
        CounterAccountViewModel NewCounter,
        IReadOnlyList<Nidly.Models.RegisteredAccount> Counters);
}
