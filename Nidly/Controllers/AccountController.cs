using System;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Nidly.Models;
using Nidly.Services;
using Nidly.ViewModels;

namespace Nidly.Controllers
{
    public class AccountController(
        IConfiguration configuration,
        AdminConsoleStore accountStore) : Controller
    {
        private static readonly PasswordHasher<RegisteredAccount> PasswordHasher = new();

        [AllowAnonymous]
        [HttpGet]
        public IActionResult Login(string? returnUrl)
        {
            return View(new LoginViewModel { ReturnUrl = returnUrl });
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            var configuredUsername = configuration["NIDLY_ADMIN_USERNAME"];
            var configuredPassword = configuration["NIDLY_ADMIN_PASSWORD"];
            RegisteredAccount? account = null;
            string role;
            string displayName;
            int? customerId = null;
            string? mobileNumber = null;
            var canBook = false;
            var canCancel = false;
            var validPassword = false;

            if (!string.IsNullOrWhiteSpace(configuredUsername)
                && string.Equals(model.Username, configuredUsername, StringComparison.OrdinalIgnoreCase))
            {
                role = "Admin";
                displayName = configuredUsername;
                validPassword = !string.IsNullOrWhiteSpace(configuredPassword)
                    && string.Equals(model.Password, configuredPassword, StringComparison.Ordinal);
            }
            else
            {
                account = await accountStore.FindAccountAsync(model.Username);
                role = account?.Role ?? string.Empty;
                displayName = account?.DisplayName ?? string.Empty;
                customerId = account?.CustomerId;
                mobileNumber = account?.MobileNumber;
                canBook = account?.CanBook == true;
                canCancel = account?.CanCancel == true;
                validPassword = account is { IsActive: true }
                    && PasswordHasher.VerifyHashedPassword(account, account.PasswordHash, model.Password)
                        != PasswordVerificationResult.Failed;
            }

            if (!validPassword)
            {
                ModelState.AddModelError("", "The username or password is incorrect.");
                return View(model);
            }

            var claims = new List<Claim>
            {
                new(ClaimTypes.Name, displayName),
                new(ClaimTypes.NameIdentifier, account?.Id.ToString() ?? configuredUsername!),
                new(ClaimTypes.Role, role)
            };
            if (customerId.HasValue)
            {
                claims.Add(new Claim("CustomerId", customerId.Value.ToString()));
            }
            if (!string.IsNullOrWhiteSpace(mobileNumber))
            {
                claims.Add(new Claim("MobileNumber", mobileNumber));
            }
            if (canBook)
            {
                claims.Add(new Claim("CanBook", "true"));
            }
            if (canCancel)
            {
                claims.Add(new Claim("CanCancel", "true"));
            }
            var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(identity));

            if (!string.IsNullOrWhiteSpace(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl))
                return Redirect(model.ReturnUrl);

            return role switch
            {
                "Admin" => RedirectToAction("Index", "Admin"),
                "Counter" => RedirectToAction("Create", "Bookings", new { counter = true }),
                _ => RedirectToAction("Index", "CustomerPortal")
            };
        }

        [AllowAnonymous]
        [HttpGet]
        public IActionResult Register()
        {
            return View(new AccountRegistrationViewModel());
        }

        [AllowAnonymous]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Register(AccountRegistrationViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var hashSubject = new RegisteredAccount(
                0, model.Username, model.Name, "Customer", null, model.MobileNumber,
                string.Empty, true, false, true);
            var passwordHash = PasswordHasher.HashPassword(hashSubject, model.Password);
            var created = await accountStore.RegisterCustomerAsync(model, passwordHash);
            if (!created)
            {
                ModelState.AddModelError(nameof(model.Username), "That username is already in use.");
                return View(model);
            }

            TempData["AccountMessage"] = "Your customer account is ready. Sign in to book tickets.";
            return RedirectToAction(nameof(Login));
        }

        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction("Login");
        }
    }
}
