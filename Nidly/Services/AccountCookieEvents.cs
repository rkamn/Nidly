using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Nidly.Models;

namespace Nidly.Services
{
    public sealed class AccountCookieEvents(AdminConsoleStore accountStore) : CookieAuthenticationEvents
    {
        public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
        {
            var principal = context.Principal;
            if (principal?.IsInRole("Admin") == true)
            {
                return;
            }

            var idValue = principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(idValue, out var accountId))
            {
                await RejectAsync(context);
                return;
            }

            var account = await accountStore.FindAccountByIdAsync(accountId);
            if (account is not { IsActive: true })
            {
                await RejectAsync(context);
                return;
            }

            var claims = new List<Claim>
            {
                new(ClaimTypes.Name, account.DisplayName),
                new(ClaimTypes.NameIdentifier, account.Id.ToString()),
                new(ClaimTypes.Role, account.Role)
            };
            if (account.CustomerId.HasValue)
            {
                claims.Add(new Claim("CustomerId", account.CustomerId.Value.ToString()));
            }
            if (!string.IsNullOrWhiteSpace(account.MobileNumber))
            {
                claims.Add(new Claim("MobileNumber", account.MobileNumber));
            }
            if (account.CanBook)
            {
                claims.Add(new Claim("CanBook", "true"));
            }
            if (account.CanCancel)
            {
                claims.Add(new Claim("CanCancel", "true"));
            }

            context.ReplacePrincipal(new ClaimsPrincipal(
                new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
            context.ShouldRenew = true;
        }

        private static async Task RejectAsync(CookieValidatePrincipalContext context)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    }
}
