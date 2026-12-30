namespace Nidly.Models
{
    public sealed record RegisteredAccount(
        int Id,
        string Username,
        string DisplayName,
        string Role,
        int? CustomerId,
        string? MobileNumber,
        string PasswordHash,
        bool CanBook,
        bool CanCancel,
        bool IsActive);
}
