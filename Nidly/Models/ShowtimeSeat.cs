namespace Nidly.Models
{
    public enum ShowtimeSeatState
    {
        Available,
        Held,
        Booked
    }

    public sealed record ShowtimeSeat(string SeatNumber, ShowtimeSeatState State);
}
