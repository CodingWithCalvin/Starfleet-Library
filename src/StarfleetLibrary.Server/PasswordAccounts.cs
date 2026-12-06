using System.Data;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

internal sealed class PasswordTimingHash(IPasswordHasher<Member> hasher)
{
    public string Hash { get; } = hasher.HashPassword(new Member(), Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
}

internal sealed class AccountMailBudget(IConfiguration configuration) : IDisposable
{
    private readonly TokenBucketRateLimiter limiter = new(new TokenBucketRateLimiterOptions
    {
        TokenLimit = Math.Max(1, configuration.GetValue("Email:MaxSendsPerHour", 200)),
        TokensPerPeriod = Math.Max(1, configuration.GetValue("Email:MaxSendsPerHour", 200)),
        ReplenishmentPeriod = TimeSpan.FromHours(1),
        AutoReplenishment = true
    });

    public bool TrySend()
    {
        using var lease = limiter.AttemptAcquire();
        return lease.IsAcquired;
    }

    public void Dispose() => limiter.Dispose();
}

internal sealed class PasswordAccounts(LibraryDatabase db, IPasswordHasher<Member> hasher, PasswordTimingHash dummy,
    IAccountEmailSender mail, AccountMailBudget mailBudget, IConfiguration configuration, IHostEnvironment environment, ILogger<PasswordAccounts> logger)
{
    public sealed record EmailRequest(string? Email);
    public sealed record LoginRequest(string? Email, string? Password);
    public sealed record DeleteAccountRequest(string? Password, string? Confirmation);
    public sealed record ConfirmRequest(string? Token, string? Password, string? DisplayName);
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private static IResult InvalidLink() => Results.BadRequest(new { error = "This link is invalid or expired. Request a new email." });

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/account", async (HttpContext context, LibraryDatabase db, IAntiforgery csrf) =>
        {
            var id = AccountAuthentication.UserId(context.User);
            var member = id == Guid.Empty ? null : await db.Members.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
            var account = member is null ? null : await db.PasswordAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.MemberId == id);
            var avatar = member is null ? null : await db.MemberProfiles.Where(p => p.MemberId == id)
                .Select(p => new { p.AvatarSource, p.AvatarVersion }).SingleOrDefaultAsync();
            return Results.Ok(new
            {
                member = member is null ? null : new { member.Id, member.DisplayName, isAdmin = member.IsAdmin || member.IsOwner,
                    member.IsOwner, email = account?.Email, hasPassword = account?.PasswordHash is not null,
                    avatarSource = avatar?.AvatarSource ?? "initials", avatarUrl = ProfileEndpoints.AvatarUrl(avatar?.AvatarVersion) },
                csrf = csrf.GetAndStoreTokens(context).RequestToken
            });
        });

        var routes = app.MapGroup("/api/account").RequireRateLimiting("password");
        routes.MapPost("/register", (EmailRequest r, HttpContext ctx, PasswordAccounts service) =>
            service.RequestEmail(r, "signup", ctx));
        routes.MapPost("/enroll", (EmailRequest r, HttpContext ctx, PasswordAccounts service) =>
            service.RequestEmail(r, "enroll", ctx)).RequireAuthorization();
        routes.MapPost("/forgot-password", (EmailRequest r, HttpContext ctx, PasswordAccounts service) =>
            service.RequestEmail(r, "reset", ctx));
        routes.MapPost("/verify", (ConfirmRequest r, HttpContext ctx, PasswordAccounts service) =>
            service.Confirm(r, false, ctx));
        routes.MapPost("/reset-password", (ConfirmRequest r, HttpContext ctx, PasswordAccounts service) =>
            service.Confirm(r, true, ctx));
        routes.MapPost("/login", (LoginRequest r, HttpContext ctx, PasswordAccounts service) =>
            service.Login(r, ctx));
        app.MapDelete("/api/account", ([FromBody] DeleteAccountRequest request, HttpContext context, PasswordAccounts service) =>
            service.DeleteAccount(request, context)).RequireAuthorization().RequireRateLimiting("password");
    }

    private async Task<IResult> RequestEmail(EmailRequest request, string purpose, HttpContext context)
    {
        var email = PasswordAccount.NormalizeEmail(request.Email);
        if (email is null) return Results.BadRequest(new { field = "email", error = "Enter a valid email address." });
        var existing = await db.PasswordAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.Email == email);
        Member? member = null;
        if (purpose == "enroll")
        {
            member = await db.Members.FindAsync(AccountAuthentication.UserId(context.User));
            if (member is null || member.Suspended) return Results.Unauthorized();
            if (await db.PasswordAccounts.AnyAsync(x => x.MemberId == member.Id && x.PasswordHash != null))
                return Results.Conflict(new { error = "This account already has a password." });
        }
        else if (existing is not null)
        {
            member = await db.Members.FindAsync(existing.MemberId);
        }

        if (member?.Suspended == true || (purpose == "reset" && existing?.PasswordHash is null)
            || (purpose == "signup" && existing?.PasswordHash is not null)
            || (purpose == "enroll" && existing is not null && existing.MemberId != member?.Id))
            return Results.Accepted();

        var now = Now;
        await db.EmailTickets.Where(x => x.ExpiresAt <= now).ExecuteDeleteAsync();
        // Later resends keep existing links valid. Limit repeats per purpose and across purposes.
        var recent = db.EmailTickets.Where(x => x.Email == email && x.CreatedAt > now - 600_000);
        if (await recent.AnyAsync(x => x.Purpose == purpose && x.CreatedAt > now - 60_000)
            || await recent.CountAsync() >= 3)
            return Results.Accepted();
        if (!mailBudget.TrySend())
            return Results.Json(new { error = "Account email is busy. Try again later." }, statusCode: 429);

        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var ticket = new EmailTicket { Hash = AccountAuthentication.Hash(token), Purpose = purpose, Email = email,
            MemberId = member?.Id, SecurityVersion = member?.SecurityVersion ?? 0, CreatedAt = now,
            ExpiresAt = now + (long)(purpose == "reset" ? TimeSpan.FromMinutes(30) : TimeSpan.FromHours(2)).TotalMilliseconds };
        db.EmailTickets.Add(ticket);
        await db.SaveChangesAsync();

        var origin = configuration["Site:Origin"]?.TrimEnd('/');
        if (string.IsNullOrEmpty(origin) && (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
            && context.Request.Host.Host is "localhost" or "127.0.0.1" or "[::1]")
            origin = $"{context.Request.Scheme}://{context.Request.Host}";
        if (string.IsNullOrEmpty(origin))
            throw new InvalidOperationException("Configure Site:Origin for account email.");
        var content = AccountEmail.Create(purpose, origin, token);
        try
        {
            await mail.SendAsync(email, content, context.RequestAborted);
        }
        catch (Exception ex) when (!context.RequestAborted.IsCancellationRequested)
        {
            // Provider diagnostics can include the recipient or message. Do not log the exception text.
            logger.LogError("Account email delivery failed ({ExceptionType}).", ex.GetType().Name);
            await db.EmailTickets.Where(x => x.Hash == ticket.Hash).ExecuteDeleteAsync();
            return Results.Json(new { error = "Account email is temporarily unavailable. Try again shortly." }, statusCode: 503);
        }
        return Results.Accepted();
    }

    private async Task<IResult> Login(LoginRequest request, HttpContext context)
    {
        var email = PasswordAccount.NormalizeEmail(request.Email);
        if (email is null || request.Password is not { Length: > 0 and <= 128 }) return LoginFailed();
        var result = await (from account in db.PasswordAccounts.AsNoTracking()
                            join member in db.Members.AsNoTracking() on account.MemberId equals member.Id
                            where account.Email == email select new { Account = account, Member = member }).SingleOrDefaultAsync();
        if (!await VerifyPassword(result?.Member, result?.Account, request.Password) || result is null) return LoginFailed();
        await SignIn(context, result.Member);
        return Results.NoContent();
    }

    private async Task<bool> VerifyPassword(Member? member, PasswordAccount? account, string password)
    {
        var hash = account?.PasswordHash;
        var verified = hasher.VerifyHashedPassword(member ?? new Member(), hash ?? dummy.Hash, password);
        if (member is null || member.Suspended || account is null || hash is null || account.RetryAfter > Now) return false;

        var credential = db.PasswordAccounts.Where(x => x.MemberId == member.Id && x.PasswordHash == hash);
        if (verified == PasswordVerificationResult.Failed)
        {
            var now = Now;
            var retryAfter = now + 10 * 60_000;
            await credential.Where(x => x.RetryAfter <= now).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.RetryAfter, x => x.FailedAttempts >= 9 ? retryAfter : 0)
                .SetProperty(x => x.FailedAttempts, x => x.FailedAttempts >= 9 ? 0 : x.FailedAttempts + 1));
            return false;
        }

        var updatedHash = verified == PasswordVerificationResult.SuccessRehashNeeded ? hasher.HashPassword(member, password) : hash;
        var matched = await credential.Where(x => x.RetryAfter <= Now).ExecuteUpdateAsync(update => update
            .SetProperty(x => x.FailedAttempts, 0).SetProperty(x => x.RetryAfter, 0L).SetProperty(x => x.PasswordHash, updatedHash));
        return matched == 1;
    }

    private async Task<IResult> DeleteAccount(DeleteAccountRequest request, HttpContext context)
    {
        if (request.Confirmation != "DELETE")
            return Results.BadRequest(new { field = "confirmation", error = "Type DELETE to confirm account deletion." });
        if (request.Password is not { Length: > 0 and <= 128 })
            return Results.BadRequest(new { field = "password", error = "Enter your current password." });

        var ct = context.RequestAborted;
        var id = AccountAuthentication.UserId(context.User);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var member = await db.Members.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (member is null) return Results.Unauthorized();
        var account = await db.PasswordAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.MemberId == id, ct);
        if (account?.PasswordHash is null)
            return Results.BadRequest(new { error = "Set up your password in Profile before deleting your account." });
        if (!await VerifyPassword(member, account, request.Password))
        {
            await transaction.CommitAsync(ct);
            return Results.BadRequest(new { field = "password", error = "Unable to confirm your current password. Check it or try again later." });
        }
        await AccountRemoval.DeleteAsync(db, member, account.Email, ct);
        db.Audit.Add(new() { ActorId = id, SubjectId = id, Action = "member.self-deleted", Reason = "Account deleted by its member." });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await context.SignOutAsync(AccountAuthentication.Cookie);
        return Results.NoContent();
    }

    private static IResult LoginFailed() => Results.Json(new { error = "Unable to sign in with those credentials." }, statusCode: 401);

    private async Task<IResult> Confirm(ConfirmRequest request, bool reset, HttpContext context)
    {
        if (request.Token is not { Length: 43 } || request.Token.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))
            return InvalidLink();
        if (request.Password is not { Length: >= 15 and <= 128 })
            return Results.BadRequest(new { field = "password", error = "Choose a password with 15 to 128 characters." });
        var displayName = request.DisplayName?.Trim();
        if (displayName?.Length > 120 || displayName?.Any(char.IsControl) == true)
            return Results.BadRequest(new { field = "displayName", error = "Choose a display name of up to 120 characters." });

        var ticketHash = AccountAuthentication.Hash(request.Token);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var now = Now;
        var ticket = await db.EmailTickets.AsNoTracking().SingleOrDefaultAsync(x => x.Hash == ticketHash && x.ExpiresAt > now);
        if (ticket is null || (reset ? ticket.Purpose != "reset" : ticket.Purpose is not ("signup" or "enroll")))
            return InvalidLink();
        var member = ticket.MemberId.HasValue ? await db.Members.FindAsync(ticket.MemberId.Value) : null;
        if (ticket.MemberId.HasValue && (member is null || member.Suspended || member.SecurityVersion != ticket.SecurityVersion))
            return InvalidLink();
        if (ticket.Purpose == "enroll" && (member is null || AccountAuthentication.UserId(context.User) != member.Id))
            return Results.BadRequest(new { error = "Open this email in the browser signed in to your original account." });

        var account = await db.PasswordAccounts.SingleOrDefaultAsync(x => x.Email == ticket.Email);
        if (reset)
        {
            if (member is null || account?.MemberId != member.Id || account.PasswordHash is null) return InvalidLink();
        }
        else
        {
            if (account is not null && (account.MemberId != member?.Id || account.PasswordHash is not null)) return InvalidLink();
            if (account is null && member is not null && await db.PasswordAccounts.AnyAsync(x => x.MemberId == member.Id)) return InvalidLink();
            if (member is null)
            {
                member = new Member { DisplayName = string.IsNullOrEmpty(displayName) ? "Library member" : displayName };
                db.Members.Add(member);
            }
            if (account is null)
            {
                account = new PasswordAccount { Email = ticket.Email, MemberId = member.Id };
                db.PasswordAccounts.Add(account);
            }
        }
        var consumed = await db.EmailTickets.Where(x => x.Hash == ticketHash && x.ExpiresAt > now).ExecuteDeleteAsync();
        if (consumed != 1) return InvalidLink();
        account.PasswordHash = hasher.HashPassword(member, request.Password);
        account.FailedAttempts = 0;
        account.RetryAfter = 0;
        if (ticket.MemberId.HasValue)
            member.SecurityVersion++;
        await db.EmailTickets.Where(x => x.Email == ticket.Email || x.MemberId == member.Id).ExecuteDeleteAsync();
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        if (!reset) await SignIn(context, member);
        return Results.NoContent();
    }

    private static Task SignIn(HttpContext context, Member member) =>
        context.SignInAsync(AccountAuthentication.Cookie, AccountAuthentication.Principal(member, AccountAuthentication.Cookie),
            new AuthenticationProperties { IsPersistent = true });
}
