using System.ComponentModel.DataAnnotations;

namespace Nidly.ViewModels
{
    public sealed class AuditoriumViewModel
    {
        [Required, StringLength(80)]
        [Display(Name = "Auditorium name")]
        public string Name { get; set; } = string.Empty;

        [Range(1, 20)]
        public int Rows { get; set; } = 4;

        [Range(1, 30)]
        [Display(Name = "Seats per row")]
        public int SeatsPerRow { get; set; } = 10;
    }
}
