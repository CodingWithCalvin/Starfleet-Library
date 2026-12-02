using System.Net.Mail;

namespace StarfleetLibrary.Server.Data;

public sealed class PasswordAccount
{
    public static string? NormalizeEmail(string? input)
    {
        var email = input?.Trim();
        if (email is not { Length: > 0 and <= 254 } || email.Any(char.IsWhiteSpace) || email.Any(char.IsControl)
            || !MailAddress.TryCreate(email, out var address) || address.Address != email || !address.Host.Contains('.'))
            return null;
        return email.Normalize().ToLowerInvariant();
    }

    public Guid MemberId { get; set; }
    public string Email { get; set; } = "";
    // An administrator can reserve a legacy member's address before the member confirms it.
    public string? PasswordHash { get; set; }
    public int FailedAttempts { get; set; }
    public long RetryAfter { get; set; }
}

public sealed class EmailTicket
{
    public string Hash { get; set; } = "";
    public string Purpose { get; set; } = "";
    public string Email { get; set; } = "";
    public Guid? MemberId { get; set; }
    public int SecurityVersion { get; set; }
    public long CreatedAt { get; set; }
    public long ExpiresAt { get; set; }
}
