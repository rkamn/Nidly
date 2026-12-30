using System.ComponentModel.DataAnnotations;
using Nidly.Models;

namespace Nidly.ViewModels
{
    public sealed class ShowtimeManagementViewModel
    {
        [Range(1, int.MaxValue)]
        public int MovieId { get; set; }

        [Required]
        [Display(Name = "Show date and time (India)")]
        public DateTime StartsAtIndia { get; set; }

        [Required]
        [Display(Name = "Auditorium")]
        public string ScreenName { get; set; } = string.Empty;

        public string Format { get; set; } = "2D";

        public IReadOnlyList<Movie> Movies { get; set; } = Array.Empty<Movie>();
        public IReadOnlyList<Auditorium> Auditoriums { get; set; } = Array.Empty<Auditorium>();
        public IReadOnlyList<Showtime> Showtimes { get; set; } = Array.Empty<Showtime>();
    }
}
