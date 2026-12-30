namespace Nidly.Models
{
    public sealed record Auditorium(int Id, string Name, int Rows, int SeatsPerRow, bool IsActive);
}
