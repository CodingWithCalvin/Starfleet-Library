using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

public static class AccountAuthentication
{
    public const string Cookie = "LibraryCookie", Bearer = "LibraryBearer";

    public static void Configure(WebApplicationBuilder builder)
    {
        builder.Services.AddAuthentication("Library")
            .AddPolicyScheme("Library", null, options => options.ForwardDefaultSelector = context =>
                context.Request.Headers.Authorization.Count > 0 ? Bearer : Cookie)
            .AddCookie(Cookie, options =>
            {
                options.Cookie.Name = "Starfleet.Session";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
                options.ExpireTimeSpan = TimeSpan.FromDays(30); options.SlidingExpiration = false;
                options.Events.OnRedirectToLogin = context => { context.Response.StatusCode = 401; return Task.CompletedTask; };
                options.Events.OnRedirectToAccessDenied = context => { context.Response.StatusCode = 403; return Task.CompletedTask; };
                options.Events.OnValidatePrincipal = async context =>
                {
                    var member = await context.HttpContext.RequestServices.GetRequiredService<LibraryDatabase>().Members
                        .AsNoTracking().SingleOrDefaultAsync(x => x.Id == UserId(context.Principal!));
                    if (member is null || member.Suspended || context.Principal!.FindFirstValue("security_version") != member.SecurityVersion.ToString())
                        context.RejectPrincipal();
                };
            })
            .AddScheme<AuthenticationSchemeOptions, LibraryBearerHandler>(Bearer, _ => { });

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
    public static string Challenge(string verifier) => WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    public static void Map(WebApplication app)
    {
        PasswordAccounts.Map(app);
        app.MapPost("/api/account/signout", async (HttpContext context, LibraryDatabase db) =>
        {
            if (context.User.Identity?.AuthenticationType == Bearer)
            {
                var hash = Hash(context.Request.Headers.Authorization.ToString()[7..]);
                await db.Sessions.Where(x => x.TokenHash == hash && x.MemberId == UserId(context.User)).ExecuteDeleteAsync();
            }
            await context.SignOutAsync(Cookie);
            return Results.NoContent();
        }).RequireAuthorization();
        app.MapPost("/api/account/revoke-all", async (HttpContext context, LibraryDatabase db) =>
        {
            var memberId = UserId(context.User);
            await db.Members.Where(x => x.Id == memberId).ExecuteUpdateAsync(setters => setters.SetProperty(x => x.SecurityVersion, x => x.SecurityVersion + 1));
            await db.Sessions.Where(x => x.MemberId == memberId).ExecuteDeleteAsync();
            await context.SignOutAsync(Cookie); return Results.NoContent();
        }).RequireAuthorization();
        app.MapPost("/api/native/start", async (NativeStart request, LibraryDatabase db) =>
        {
            if (request.Client is not ("windows" or "iphone") || request.Challenge is not { Length: 43 } || request.Challenge.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))
                return Results.BadRequest(new { error = "Invalid sign-in request." });
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await db.NativeLogins.Where(x => x.ExpiresAt < now).ExecuteDeleteAsync();
            var login = new NativeLogin { Client = request.Client, Challenge = request.Challenge, ExpiresAt = now + 300000 };
            db.NativeLogins.Add(login); await db.SaveChangesAsync();
            return Results.Ok(new { login.Id, verificationPath = "/?connect=" + login.Id, expiresIn = 300 });
        }).RequireRateLimiting("signin");
        app.MapGet("/api/native/{id:guid}", async (Guid id, LibraryDatabase db) =>
        {
            var login = await db.NativeLogins.FindAsync(id);
            return login is not null && login.ExpiresAt > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                ? Results.Ok(new { login.Id, login.Client, comparisonCode = login.Id.ToString("N")[..8].ToUpperInvariant() }) : Results.NotFound();
        }).RequireAuthorization();
        app.MapPost("/api/native/{id:guid}/approve", async (Guid id, HttpContext context, LibraryDatabase db) =>
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var count = await db.NativeLogins.Where(x => x.Id == id && x.MemberId == null && x.ExpiresAt > now)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.MemberId, UserId(context.User)));
            return count == 1 ? Results.NoContent() : Results.Conflict(new { error = "Sign-in expired or already completed." });
        }).RequireAuthorization();
        app.MapPost("/api/native/exchange", async (NativeExchange request, LibraryDatabase db) =>
        {
            if (request.Verifier is not { Length: >= 43 and <= 128 } || request.Verifier.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_' and not '.' and not '~'))
                return Results.BadRequest(new { error = "Invalid sign-in proof." });
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var login = await db.NativeLogins.FindAsync(request.Id);
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (login is null || login.ExpiresAt <= now || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(login.Challenge), Encoding.ASCII.GetBytes(Challenge(request.Verifier))))
                return Results.BadRequest(new { error = "Sign-in expired or invalid." });
            if (login.MemberId is null) return Results.Json(new { pending = true }, statusCode: 202);
            var member = await db.Members.FindAsync(login.MemberId.Value);
            if (member is null || member.Suspended) return Results.Unauthorized();
            var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            var expiresAt = now + (long)TimeSpan.FromDays(30).TotalMilliseconds;
            db.Sessions.Add(new() { TokenHash = Hash(token), MemberId = member.Id, SecurityVersion = member.SecurityVersion, ExpiresAt = expiresAt });
            db.NativeLogins.Remove(login);
            await db.SaveChangesAsync(); await transaction.CommitAsync();
            return Results.Ok(new { token, expiresAt, member = new { member.Id, member.DisplayName } });
        }).RequireRateLimiting("poll");
    }

    public sealed record NativeStart(string Client, string Challenge);
    public sealed record NativeExchange(Guid Id, string Verifier);
}

public sealed class LibraryBearerHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
    UrlEncoder encoder, LibraryDatabase db) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.Ordinal) || header.Length != 50) return AuthenticateResult.Fail("Invalid session.");
        var tokenHash = AccountAuthentication.Hash(header[7..]);
        var session = await db.Sessions.AsNoTracking().SingleOrDefaultAsync(x => x.TokenHash == tokenHash);
        if (session is null || session.ExpiresAt <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) return AuthenticateResult.Fail("Session expired.");
        var member = await db.Members.AsNoTracking().SingleOrDefaultAsync(x => x.Id == session.MemberId);
        if (member is null || member.Suspended || member.SecurityVersion != session.SecurityVersion) return AuthenticateResult.Fail("Session revoked.");
        return AuthenticateResult.Success(new AuthenticationTicket(AccountAuthentication.Principal(member, Scheme.Name), Scheme.Name));
    }
}
