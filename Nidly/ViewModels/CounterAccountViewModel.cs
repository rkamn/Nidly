using System.ComponentModel.DataAnnotations;

namespace Nidly.ViewModels
{
    public sealed class CounterAccountViewModel
    {
        [Required, StringLength(50, MinimumLength = 3)]
        [RegularExpression(@"^[a-zA-Z0-9._-]+$", ErrorMessage = "Use letters, numbers, dots, underscores, or hyphens.")]
        public string Username { get; set; } = string.Empty;

        [Required, StringLength(100, MinimumLength = 8)]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [Required, StringLength(150)]
        [Display(Name = "Staff name")]
        public string DisplayName { get; set; } = string.Empty;

        public bool CanBook { get; set; }
        public bool CanCancel { get; set; }
    }
}
