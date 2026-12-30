using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.FileProviders;
using Nidly.Services;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Nidly");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Configure the MySQL connection string with the ConnectionStrings__Nidly environment variable.");
}

builder.Services.AddControllersWithViews();
builder.Services.AddSingleton(new NidlyDataStore(connectionString));
builder.Services.AddSingleton(new MovieBookingStore(connectionString));
builder.Services.AddSingleton(new AdminConsoleStore(connectionString));
builder.Services.AddScoped<AccountCookieEvents>();
builder.Services.AddHttpClient<RazorpayClient>(client =>
{
    client.BaseAddress = new Uri("https://api.razorpay.com/v1/");
});
builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.Cookie.Name = "Nidly.Admin";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.EventsType = typeof(AccountCookieEvents);
    });
builder.Services.AddAuthorization();

var app = builder.Build();

await app.Services.GetRequiredService<NidlyDataStore>().InitializeAsync();
await app.Services.GetRequiredService<MovieBookingStore>().InitializeAsync();
await app.Services.GetRequiredService<AdminConsoleStore>().InitializeAsync();

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(Path.Combine(app.Environment.ContentRootPath, "Content")),
    RequestPath = "/Content"
});
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(Path.Combine(app.Environment.ContentRootPath, "Scripts")),
    RequestPath = "/Scripts"
});
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(Path.Combine(app.Environment.ContentRootPath, "fonts")),
    RequestPath = "/fonts"
});

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
