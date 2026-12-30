using System.ComponentModel.DataAnnotations;

namespace Nidly.ViewModels
{
    public sealed class PaymentConfirmationViewModel
    {
        [Range(1, int.MaxValue)]
        public int BookingId { get; set; }

        [Required]
        public string OrderId { get; set; } = string.Empty;

        [Required]
        public string PaymentId { get; set; } = string.Empty;

        [Required]
        public string Signature { get; set; } = string.Empty;
    }
}
