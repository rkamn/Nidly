using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using Nidly.Models;
using Nidly.Services;
using Nidly.ViewModels;
using QRCoder;

namespace Nidly.Controllers
{
    [Authorize]
    public sealed class BookingsController(
        NidlyDataStore dataStore,
        MovieBookingStore bookingStore,
        RazorpayClient razorpayClient,
        ILogger<BookingsController> logger) : Controller
    {
        [HttpGet]
        public async Task<IActionResult> Create(int? movieId, bool counter = false)
        {
            if (!CanStartBooking())
            {
                return Forbid();
            }
            var movies = await dataStore.GetMoviesAsync();
            if (movieId.HasValue && movies.All(movie => movie.Id != movieId.Value))
            {
                return NotFound();
            }

            var viewModel = new BookingViewModel
            {
                MovieId = movieId ?? 0,
                IsCounterSale = User.IsInRole("Counter") || (User.IsInRole("Admin") && counter),
                MobileNumber = User.FindFirstValue("MobileNumber") ?? string.Empty
            };

            await PopulateOptionsAsync(viewModel);
            return View(viewModel);
        }

        [HttpGet]
        public async Task<IActionResult> AvailableSeats(int showtimeId)
        {
            var seats = await bookingStore.GetSeatStatusesAsync(showtimeId);
            return Json(seats.Select(seat => new
            {
                seat.SeatNumber,
                State = seat.State.ToString()
            }));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(BookingViewModel viewModel)
        {
            if (!CanStartBooking())
            {
                return Forbid();
            }
            var isCounterSale = User.IsInRole("Counter")
                || (User.IsInRole("Admin") && viewModel.IsCounterSale);
            viewModel.IsCounterSale = isCounterSale;
            if (isCounterSale && viewModel.CounterPaymentMethod is not ("CounterCash" or "CounterOnline"))
            {
                ModelState.AddModelError(nameof(viewModel.CounterPaymentMethod), "Choose cash or online payment.");
            }

            if (viewModel.SeatNumbers is null || viewModel.SeatNumbers.Length == 0)
            {
                ModelState.AddModelError(nameof(viewModel.SeatNumbers), "Select one seat per person.");
            }

            int? customerId = null;
            var customerName = User.IsInRole("Customer")
                ? User.Identity?.Name ?? "Customer"
                : "Guest";
            if (isCounterSale)
            {
                customerName = string.IsNullOrWhiteSpace(viewModel.CustomerName)
                    ? "Guest"
                    : viewModel.CustomerName.Trim();
            }
            if (ModelState.IsValid)
            {
                if (User.IsInRole("Customer"))
                {
                    if (!int.TryParse(User.FindFirstValue("CustomerId"), out var signedInCustomerId)
                        || string.IsNullOrWhiteSpace(User.FindFirstValue("MobileNumber"))
                        || !string.Equals(
                            viewModel.MobileNumber,
                            User.FindFirstValue("MobileNumber"),
                            StringComparison.Ordinal))
                    {
                        ModelState.AddModelError(
                            nameof(viewModel.MobileNumber),
                            "Use the mobile number attached to your customer account.");
                    }
                    else
                    {
                        customerId = signedInCustomerId;
                    }
                }
                else
                {
                    var matchingCustomers = await dataStore.FindCustomersByMobileNumberAsync(viewModel.MobileNumber);
                    if (matchingCustomers.Count == 1)
                    {
                        customerId = matchingCustomers[0].Id;
                        if (!isCounterSale)
                        {
                            customerName = matchingCustomers[0].Name;
                        }
                    }
                }
            }

            if (!ModelState.IsValid)
            {
                await PopulateOptionsAsync(viewModel);
                return View(viewModel);
            }

            var result = await bookingStore.CreatePendingBookingAsync(
                viewModel.MovieId,
                customerId,
                customerName,
                viewModel.MobileNumber.Trim(),
                viewModel.ShowtimeId,
                viewModel.SeatNumbers,
                viewModel.CouponCode,
                counterPaymentMethod: isCounterSale ? viewModel.CounterPaymentMethod : null,
                createdByAccountId: TryGetAccountId());
            if (result.Booking is null)
            {
                if (result.ErrorField is null || result.ErrorMessage is null)
                {
                    throw new InvalidOperationException("The booking service returned an invalid result.");
                }

                ModelState.AddModelError(result.ErrorField, result.ErrorMessage);
                await PopulateOptionsAsync(viewModel);
                return View(viewModel);
            }

            if (result.TicketCode is null)
            {
                throw new InvalidOperationException("The booking service returned an incomplete ticket.");
            }

            if (result.Booking.Total == 0m || isCounterSale)
            {
                return RedirectToAction(nameof(Confirmation), new { ticketCode = result.TicketCode });
            }

            if (result.HoldExpiresAtUtc is null)
            {
                throw new InvalidOperationException("The booking service returned an incomplete payment hold.");
            }

            if (!razorpayClient.IsTestModeConfigured)
            {
                await bookingStore.ReleasePendingBookingAsync(result.Booking.Id);
                ModelState.AddModelError(
                    string.Empty,
                    "Razorpay test checkout isn't configured. Set RAZORPAY_KEY_ID and RAZORPAY_KEY_SECRET.");
                await PopulateOptionsAsync(viewModel);
                return View(viewModel);
            }

            string orderId;
            try
            {
                orderId = await razorpayClient.CreateOrderAsync(
                    result.Booking.Total,
                    $"NIDLY-{result.TicketCode}");
            }
            catch (RazorpayApiException exception)
            {
                logger.LogWarning(exception, "Razorpay test order creation failed for booking {BookingId}.", result.Booking.Id);
                await bookingStore.ReleasePendingBookingAsync(result.Booking.Id);
                ModelState.AddModelError(string.Empty, "Payment checkout could not be started. Please try again.");
                await PopulateOptionsAsync(viewModel);
                return View(viewModel);
            }
            catch (HttpRequestException exception)
            {
                logger.LogError(exception, "Razorpay test API could not be reached for booking {BookingId}.", result.Booking.Id);
                await bookingStore.ReleasePendingBookingAsync(result.Booking.Id);
                ModelState.AddModelError(string.Empty, "Payment checkout is temporarily unavailable. Please try again.");
                await PopulateOptionsAsync(viewModel);
                return View(viewModel);
            }

            await bookingStore.SetRazorpayOrderIdAsync(result.Booking.Id, orderId);
            return RedirectToAction(nameof(Pay), new { bookingId = result.Booking.Id });
        }

        [HttpGet]
        public async Task<IActionResult> Pay(int bookingId)
        {
            if (!razorpayClient.IsTestModeConfigured)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, "Razorpay test checkout is not configured.");
            }

            var checkout = await bookingStore.FindPendingCheckoutAsync(
                bookingId,
                User.IsInRole("Customer") ? TryGetCustomerId() : null);
            return checkout is null
                ? NotFound()
                : View("Payment", new PaymentViewModel(checkout, razorpayClient.KeyId));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ConfirmPayment(PaymentConfirmationViewModel viewModel)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest("Payment confirmation is incomplete.");
            }

            if (User.IsInRole("Customer")
                && await bookingStore.FindPendingCheckoutAsync(
                    viewModel.BookingId,
                    TryGetCustomerId()) is null)
            {
                return NotFound();
            }

            if (!razorpayClient.VerifyPaymentSignature(
                    viewModel.OrderId,
                    viewModel.PaymentId,
                    viewModel.Signature))
            {
                return BadRequest("Payment signature verification failed.");
            }

            if (!await razorpayClient.IsCapturedPaymentForOrderAsync(viewModel.PaymentId, viewModel.OrderId))
            {
                return BadRequest("Razorpay has not confirmed a captured payment for this order.");
            }

            var result = await bookingStore.CompletePaymentAsync(
                viewModel.BookingId,
                viewModel.OrderId,
                viewModel.PaymentId);
            return result.Succeeded
                ? RedirectToAction(nameof(Confirmation), new { ticketCode = result.TicketCode })
                : BadRequest(result.ErrorMessage);
        }

        [AllowAnonymous]
        [HttpGet]
        public async Task<IActionResult> Confirmation(string ticketCode)
        {
            if (string.IsNullOrWhiteSpace(ticketCode) || ticketCode.Length != 32)
            {
                return NotFound();
            }

            var ticket = await bookingStore.FindPaidTicketAsync(ticketCode);
            return ticket is null ? NotFound() : View(ticket);
        }

        [AllowAnonymous]
        [HttpGet]
        public async Task<IActionResult> Ticket(string ticketCode)
        {
            if (string.IsNullOrWhiteSpace(ticketCode) || ticketCode.Length != 32)
            {
                return NotFound();
            }

            var ticket = await bookingStore.FindPaidTicketAsync(ticketCode);
            if (ticket is null)
            {
                return NotFound();
            }

            var ticketUrl = Url.Action(
                nameof(Ticket),
                "Bookings",
                new { ticketCode = ticket.TicketCode },
                Request.Scheme)
                ?? throw new InvalidOperationException("The ticket URL could not be generated.");

            using var qrGenerator = new QRCodeGenerator();
            using var qrData = qrGenerator.CreateQrCode(ticketUrl, QRCodeGenerator.ECCLevel.Q);
            var qrSvg = new SvgQRCode(qrData).GetGraphic(8);
            var qrCodeDataUri = $"data:image/svg+xml;base64,{Convert.ToBase64String(Encoding.UTF8.GetBytes(qrSvg))}";

            return View(new TicketViewModel(ticket, ticketUrl, qrCodeDataUri));
        }

        private async Task PopulateOptionsAsync(BookingViewModel viewModel)
        {
            viewModel.Movies = await dataStore.GetMoviesAsync();
            viewModel.Coupon = await dataStore.FindCouponAsync(BookingPolicy.NewYearCouponCode);
            viewModel.FreeCoupon = await dataStore.FindCouponAsync(BookingPolicy.FreeCouponCode);
            viewModel.Showtimes = await bookingStore.GetShowtimesAsync();
        }

        [HttpGet]
        [Authorize(Roles = "Admin,Counter")]
        public IActionResult Cancel()
        {
            if (User.IsInRole("Counter") && !User.HasClaim("CanCancel", "true"))
            {
                return Forbid();
            }
            return View();
        }

        [HttpPost]
        [Authorize(Roles = "Admin,Counter")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Cancel(string ticketNumber)
        {
            if (User.IsInRole("Counter") && !User.HasClaim("CanCancel", "true"))
            {
                return Forbid();
            }
            if (string.IsNullOrWhiteSpace(ticketNumber)
                || ticketNumber.Length != 8
                || ticketNumber.Any(character => character is < '0' or > '9'))
            {
                ModelState.AddModelError(nameof(ticketNumber), "Enter the 8-digit ticket number printed on the ticket.");
                return View();
            }

            var cancelled = await bookingStore.CancelTicketAsync(
                ticketNumber,
                customerId: null,
                cancelledByAccountId: TryGetAccountId(),
                isCustomerRequest: false);
            TempData[cancelled ? "TicketCancelSuccess" : "TicketCancelError"] = cancelled
                ? "Ticket cancelled. Any paid amount is flagged for manual refund."
                : "This ticket could not be cancelled. It may be invalid, already cancelled, or the show has started.";
            return RedirectToAction(nameof(Cancel));
        }

        private bool CanStartBooking() =>
            User.IsInRole("Admin")
            || User.IsInRole("Customer")
            || (User.IsInRole("Counter") && User.HasClaim("CanBook", "true"));

        private int? TryGetAccountId() =>
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var accountId)
                ? accountId
                : null;

        private int? TryGetCustomerId() =>
            int.TryParse(User.FindFirstValue("CustomerId"), out var customerId)
                ? customerId
                : null;
    }
}
