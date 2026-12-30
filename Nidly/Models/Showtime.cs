namespace Nidly.Models
{
    public sealed record Showtime(
        int Id,
        int MovieId,
        string MovieName,
        DateTime StartsAtUtc,
        string ScreenName,
        string Format);
}
