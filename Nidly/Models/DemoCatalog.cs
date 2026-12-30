namespace Nidly.Models
{
    public static class DemoCatalog
    {
        public static IReadOnlyList<Movie> Movies { get; } = Array.AsReadOnly(new[]
        {
            new Movie { Id = 1, Name = "3 Idiot" },
            new Movie { Id = 2, Name = "Koi Mil Gya" }
        });

        public static IReadOnlyList<Customer> Customers { get; } = Array.AsReadOnly(new[]
        {
            new Customer { Id = 1, Name = "Harry Potter" },
            new Customer { Id = 2, Name = "Khushboo Singh" }
        });

        public static Movie? FindMovie(int id) => Movies.SingleOrDefault(movie => movie.Id == id);

        public static Customer? FindCustomer(int id) => Customers.SingleOrDefault(customer => customer.Id == id);
    }
}
