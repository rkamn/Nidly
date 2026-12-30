using System.ComponentModel.DataAnnotations;

namespace Nidly.Models
{
    public class Customer
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter a mobile number.")]
        [RegularExpression(@"^[6-9][0-9]{9}$", ErrorMessage = "Enter a valid 10-digit Indian mobile number.")]
        public string? MobileNumber { get; set; }
    }
}

