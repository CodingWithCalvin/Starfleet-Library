using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

public static class AccountAuthentication
{
    public const string Cookie = "LibraryCookie";

    public static void Configure(WebApplicationBuilder builder)
    {
        builder.Services.AddAuthentication(Cookie).AddCookie(Cookie, options =>
        {
            options.Cookie.Name = "Starfleet.Session";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.ExpireTimeSpan = TimeSpan.FromDays(30);
            options.SlidingExpiration = false;
            options.Events.OnRedirectToLogin = context => { context.Response.StatusCode = 401; return Task.CompletedTask; };
            options.Events.OnRedirectToAccessDenied = context => { context.Response.StatusCode = 403; return Task.CompletedTask; };
            options.Events.OnValidatePrincipal = async context =>
            {
                var member = await context.HttpContext.RequestServices.GetRequiredService<LibraryDatabase>().Members
                    .AsNoTracking().SingleOrDefaultAsync(x => x.Id == UserId(context.Principal!));
                if (member is null || member.Suspended || context.Principal!.FindFirstValue("security_version") != member.SecurityVersion.ToString())
                    context.RejectPrincipal();
            };
        });
        builder.Services.AddSingleton<IPasswordHasher<Member>, PasswordHasher<Member>>();
        builder.Services.AddSingleton<PasswordTimingHash>();
        builder.Services.AddSingleton<AccountMailBudget>();
        builder.Services.AddScoped<PasswordAccounts>();
        builder.Services.AddAccountEmail(builder.Configuration);
        builder.Services.AddAuthorization();
        builder.Services.AddAntiforgery(options => options.HeaderName = "X-CSRF-Token");
    }

    public static Guid UserId(ClaimsPrincipal principal) => Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : Guid.Empty;
    public static ClaimsPrincipal Principal(Member member, string scheme) => new(new ClaimsIdentity([
        new(ClaimTypes.NameIdentifier, member.Id.ToString()), new(ClaimTypes.Name, member.DisplayName),
        new("security_version", member.SecurityVersion.ToString())], scheme));
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    public static void Map(WebApplication app)
    {
        PasswordAccounts.Map(app);
        app.MapPost("/api/account/signout", async (HttpContext context) =>
        {
            await context.SignOutAsync(Cookie);
            return Results.NoContent();
        }).RequireAuthorization();
        app.MapPost("/api/account/revoke-all", async (HttpContext context, LibraryDatabase db) =>
        {
            var memberId = UserId(context.User);
            await db.Members.Where(x => x.Id == memberId).ExecuteUpdateAsync(setters => setters.SetProperty(x => x.SecurityVersion, x => x.SecurityVersion + 1));
            await context.SignOutAsync(Cookie);
            return Results.NoContent();
        }).RequireAuthorization();
    }
}
