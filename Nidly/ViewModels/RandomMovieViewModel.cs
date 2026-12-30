using Nidly.Models;

namespace Nidly.ViewModels
{ 
      public class RandomMovieViewModel
		{
		public Movie Movie { get; set; } = new Movie();
		public IReadOnlyList<Customer> Customers { get; set; } = Array.Empty<Customer>();
		}
}
