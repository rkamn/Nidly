using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nidly.Services;

namespace Nidly.Controllers
{
    [Authorize(Roles = "Customer")]
    public sealed class CustomerPortalController(MovieBookingStore bookingStore) : Controller
    {
        [HttpGet]
        public async Task<IActionResult> Index()
        {
            if (!int.TryParse(User.FindFirstValue("CustomerId"), out var customerId))
            {
                return Forbid();
            }
            return View(await bookingStore.GetCustomerTicketsAsync(customerId));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Cancel(string ticketCode)
        {
            if (!int.TryParse(User.FindFirstValue("CustomerId"), out var customerId)
                || !int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var accountId))
            {
                return Forbid();
            }

            var cancelled = await bookingStore.CancelTicketAsync(
                ticketCode,
                customerId,
                accountId,
                isCustomerRequest: true);
            TempData[cancelled ? "TicketCancelSuccess" : "TicketCancelError"] = cancelled
                ? "Your ticket was cancelled. Any paid amount requires a manual refund."
                : "This ticket could not be cancelled. It may be invalid, already cancelled, or the show has started.";
            return RedirectToAction(nameof(Index));
        }
    }
}
