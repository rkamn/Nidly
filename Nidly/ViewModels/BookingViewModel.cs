using System.ComponentModel.DataAnnotations;
using Nidly.Models;

namespace Nidly.ViewModels
{
    public sealed class BookingViewModel
    {
        [Range(1, int.MaxValue, ErrorMessage = "Choose a movie.")]
        [Display(Name = "Movie")]
        public int MovieId { get; set; }

        [Required(ErrorMessage = "Enter a mobile number.")]
        [RegularExpression(@"^[6-9][0-9]{9}$", ErrorMessage = "Enter a valid 10-digit Indian mobile number.")]
        [Display(Name = "Mobile number (required)")]
        public string MobileNumber { get; set; } = string.Empty;

        [StringLength(150)]
        [Display(Name = "Customer name (optional)")]
        public string CustomerName { get; set; } = "Guest";

        [Range(1, int.MaxValue, ErrorMessage = "Choose a showtime.")]
        [Display(Name = "Showtime")]
        public int ShowtimeId { get; set; }

        [MinLength(1, ErrorMessage = "Select one seat per person.")]
        public string[] SeatNumbers { get; set; } = Array.Empty<string>();

        [StringLength(32)]
        [Display(Name = "Coupon code")]
        public string? CouponCode { get; set; }

        public bool IsCounterSale { get; set; }

        [Display(Name = "Payment received")]
        public string CounterPaymentMethod { get; set; } = "CounterCash";

        public Coupon? Coupon { get; set; }

        public Coupon? FreeCoupon { get; set; }

        public IReadOnlyList<Movie> Movies { get; set; } = Array.Empty<Movie>();

        public IReadOnlyList<Showtime> Showtimes { get; set; } = Array.Empty<Showtime>();
    }
}
