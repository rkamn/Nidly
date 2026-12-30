using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nidly.Services;
using Nidly.ViewModels;

namespace Nidly.Controllers
{
    [Authorize(Roles = "Admin")]
    public sealed class ShowtimesController(
        MovieBookingStore bookingStore,
        AdminConsoleStore adminStore,
        NidlyDataStore dataStore) : Controller
    {
        [HttpGet]
        public async Task<IActionResult> Index()
        {
            return View(await BuildViewModelAsync());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(ShowtimeManagementViewModel model)
        {
            var indiaTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
            var nowInIndia = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, indiaTimeZone);
            if (model.StartsAtIndia <= nowInIndia)
            {
                ModelState.AddModelError(nameof(model.StartsAtIndia), "Choose a future show date and time.");
            }

            if (model.Format is not ("2D" or "3D"))
            {
                ModelState.AddModelError(nameof(model.Format), "Choose a valid show format.");
            }

            if (!ModelState.IsValid)
            {
                return View("Index", await BuildViewModelAsync(model));
            }

            var showtimeUtc = TimeZoneInfo.ConvertTimeToUtc(
                DateTime.SpecifyKind(model.StartsAtIndia, DateTimeKind.Unspecified),
                indiaTimeZone);
            var auditorium = (await adminStore.GetAuditoriumsAsync())
                .FirstOrDefault(item => item.Name == model.ScreenName && item.IsActive);
            var created = auditorium is not null && await bookingStore.CreateShowtimeAsync(
                model.MovieId,
                showtimeUtc,
                model.ScreenName,
                model.Format,
                auditorium.Rows,
                auditorium.SeatsPerRow);
            if (!created)
            {
                ModelState.AddModelError(string.Empty, "Check the selected movie and auditorium. That auditorium may already have a show at this time.");
                return View("Index", await BuildViewModelAsync(model));
            }

            TempData["ShowtimeFormatSuccess"] = "Showtime created and seats are ready for booking.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateFormat(int showtimeId, string format)
        {
            if (showtimeId < 1 || format is not ("2D" or "3D"))
            {
                TempData["ShowtimeFormatError"] = "Select a valid showtime and format.";
                return RedirectToAction(nameof(Index));
            }

            var updated = await bookingStore.UpdateShowtimeFormatAsync(showtimeId, format);
            TempData[updated ? "ShowtimeFormatSuccess" : "ShowtimeFormatError"] = updated
                ? "Showtime format saved."
                : "This showtime can no longer be changed because it has started or has an active booking or issued ticket.";
            return RedirectToAction(nameof(Index));
        }

        private async Task<ShowtimeManagementViewModel> BuildViewModelAsync(
            ShowtimeManagementViewModel? model = null)
        {
            model ??= new ShowtimeManagementViewModel();
            if (model.StartsAtIndia == default)
            {
                var indiaTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
                var nowInIndia = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, indiaTimeZone);
                var showDate = nowInIndia.Date.AddDays(nowInIndia.TimeOfDay >= new TimeSpan(18, 30, 0) ? 1 : 0);
                model.StartsAtIndia = showDate.AddHours(18).AddMinutes(30);
            }
            return new ShowtimeManagementViewModel
            {
                MovieId = model.MovieId,
                StartsAtIndia = model.StartsAtIndia,
                ScreenName = model.ScreenName,
                Format = model.Format,
                Movies = await dataStore.GetMoviesAsync(),
                Auditoriums = (await adminStore.GetAuditoriumsAsync()).Where(item => item.IsActive).ToArray(),
                Showtimes = await bookingStore.GetShowtimesAsync()
            };
        }
    }
}
