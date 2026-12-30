using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nidly.Models;
using Nidly.Services;

namespace Nidly.Controllers
{
    [Authorize]
    public class CustomersController(
        NidlyDataStore dataStore,
        AdminConsoleStore accountStore) : Controller
    {
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Index()
        {
            return View(await dataStore.GetCustomersAsync());
        }

        public async Task<IActionResult> Details(int id)
        {
            if (!User.IsInRole("Admin")
                && (!int.TryParse(User.FindFirstValue("CustomerId"), out var customerId)
                    || customerId != id))
            {
                return Forbid();
            }

            var customer = await dataStore.FindCustomerAsync(id);
            if (customer == null)
                return NotFound();

            return View(customer);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateMobileNumber(Customer customer)
        {
            if (!User.IsInRole("Admin")
                && (!int.TryParse(User.FindFirstValue("CustomerId"), out var customerId)
                    || customerId != customer.Id))
            {
                return Forbid();
            }

            var savedCustomer = await dataStore.FindCustomerAsync(customer.Id);
            if (savedCustomer is null)
            {
                return NotFound();
            }

            if (!ModelState.IsValid)
            {
                savedCustomer.MobileNumber = customer.MobileNumber;
                return View("Details", savedCustomer);
            }

            await dataStore.UpdateCustomerMobileNumberAsync(customer.Id, customer.MobileNumber!);
            await accountStore.UpdateCustomerAccountMobileAsync(customer.Id, customer.MobileNumber!);
            TempData["CustomerProfileMessage"] = "Mobile number saved to the customer profile.";
            return RedirectToAction(nameof(Details), new { id = customer.Id });
        }
    }
}
    