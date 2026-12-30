using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nidly.Models;
using Nidly.Services;
using Nidly.ViewModels;

namespace Nidly.Controllers
{
    [Authorize]
    public class MoviesController(NidlyDataStore dataStore) : Controller
    {
        public async Task<IActionResult> Index()
        {
            return View(await dataStore.GetMoviesAsync());
        }

    // GET: Movies/Random
        public async Task<IActionResult> Random()
        {
            var movies = await dataStore.GetMoviesAsync();
            if (movies.Count == 0)
            {
                return NotFound();
            }

            var viewModel = new RandomMovieViewModel
            {
                Movie = movies[System.Random.Shared.Next(movies.Count)],
                Customers = await dataStore.GetCustomersAsync()
            };

            return View(viewModel);
        }
    }
}