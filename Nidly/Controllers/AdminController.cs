using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Nidly.Models;
using Nidly.Services;
using Nidly.ViewModels;

namespace Nidly.Controllers
{
    [Authorize(Roles = "Admin")]
    public sealed class AdminController(AdminConsoleStore store) : Controller
    {
        private static readonly PasswordHasher<RegisteredAccount> PasswordHasher = new();

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            return View(await store.GetDashboardAsync());
        }

        [HttpGet]
        public async Task<IActionResult> Counters()
        {
            return View(new CounterManagementViewModel(
                new CounterAccountViewModel { CanBook = true },
                await store.GetCountersAsync()));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateCounter(CounterManagementViewModel viewModel)
        {
            if (!ModelState.IsValid)
            {
                return View("Counters", new CounterManagementViewModel(
                    viewModel.NewCounter, await store.GetCountersAsync()));
            }

            var input = viewModel.NewCounter;
            var account = new RegisteredAccount(
                0, input.Username, input.DisplayName, "Counter", null, null, string.Empty,
                input.CanBook, input.CanCancel, true);
            var hash = PasswordHasher.HashPassword(account, input.Password);
            if (!await store.CreateCounterAsync(input, hash))
            {
                ModelState.AddModelError("NewCounter.Username", "That username is already in use.");
                return View("Counters", new CounterManagementViewModel(input, await store.GetCountersAsync()));
            }

            TempData["AdminMessage"] = "Counter account created.";
            return RedirectToAction(nameof(Counters));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateCounter(int id, bool canBook, bool canCancel, bool isActive)
        {
            if (!await store.UpdateCounterPermissionsAsync(id, canBook, canCancel, isActive))
            {
                return NotFound();
            }
            TempData["AdminMessage"] = "Counter permissions saved.";
            return RedirectToAction(nameof(Counters));
        }

        [HttpGet]
        public async Task<IActionResult> Auditoriums()
        {
            ViewBag.Auditoriums = await store.GetAuditoriumsAsync();
            return View(new AuditoriumViewModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Auditoriums(AuditoriumViewModel model)
        {
            if (ModelState.IsValid)
            {
                try
                {
                    if (await store.CreateAuditoriumAsync(model.Name, model.Rows, model.SeatsPerRow))
                    {
                        TempData["AdminMessage"] = "Auditorium created. You can now assign it to a show.";
                        return RedirectToAction(nameof(Auditoriums));
                    }
                    ModelState.AddModelError(nameof(model.Name), "An auditorium with this name already exists.");
                }
                catch (MySqlConnector.MySqlException exception) when (exception.ErrorCode == MySqlConnector.MySqlErrorCode.DuplicateKeyEntry)
                {
                    ModelState.AddModelError(nameof(model.Name), "An auditorium with this name already exists.");
                }
            }
            ViewBag.Auditoriums = await store.GetAuditoriumsAsync();
            return View(model);
        }
    }
}
