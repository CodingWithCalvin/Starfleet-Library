using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Azure.Communication.Email;
using StarfleetLibrary.Server;

namespace StarfleetLibrary.Server.Tests;

internal sealed class TestMailbox : IAccountEmailSender
{
    private readonly Dictionary<string, EmailContent> messages = new(StringComparer.OrdinalIgnoreCase);

    public Task SendAsync(string recipient, EmailContent content, CancellationToken cancellationToken = default)
    {
        messages[recipient] = content;
        return Task.CompletedTask;
    }

    public string TakeToken(string email, string action, bool enrollment = false)
    {
        if (!messages.Remove(email, out var message))
            throw new Exception("Expected an account email in the test mailbox.");
        if (string.IsNullOrWhiteSpace(message.PlainText) || string.IsNullOrWhiteSpace(message.Html))
            throw new Exception("The account email needs both HTML and plain-text alternatives.");

        var html = WebUtility.HtmlDecode(message.Html);
        var plain = message.PlainText;
        if (!message.Subject.Contains("Starfleet Library", StringComparison.OrdinalIgnoreCase) ||
            !Regex.IsMatch(html, @"Starfleet\s+Library", RegexOptions.IgnoreCase))
            throw new Exception("The account email lost its Starfleet Library branding.");
        if (Regex.IsMatch(plain, @"</?(html|body|table|img|a|p)\b", RegexOptions.IgnoreCase))
            throw new Exception("The plain-text alternative contains HTML markup.");

        var expiry = action == "reset" ? @"(?:30|thirty)\s+minutes" : @"(?:2|two)\s+hours";
        foreach (var body in new[] { plain, Regex.Replace(html, "<[^>]+>", " ") })
        {
            if (!Regex.IsMatch(body, expiry, RegexOptions.IgnoreCase) ||
                !body.Contains("password", StringComparison.OrdinalIgnoreCase))
                throw new Exception("An email alternative lost its password instructions or link lifetime.");
            if (enrollment && !body.Contains("browser", StringComparison.OrdinalIgnoreCase))
                throw new Exception("Existing members need the same-browser instruction in both email alternatives.");
        }

        var link = Regex.Match(plain, @"https://library\.example/\?auth=" + action + @"#token=([A-Za-z0-9_-]{43})(?![A-Za-z0-9_-])");
        if (!link.Success || !Regex.IsMatch(html, """(?i:\bhref)\s*=\s*(["'])""" + Regex.Escape(link.Value) + @"\1"))
            throw new Exception("The HTML action and plain-text fallback must link to the same account operation and token.");
        return link.Groups[1].Value;
    }
}

internal static class PasswordChecks
{
    public static async Task<(string Email, string Password)> Run(Func<HttpClient> clientFactory, TestMailbox mailbox,
        HttpClient existingMember, Guid memberId)
    {
        const string email = "member@example.test";
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var newPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        using var first = clientFactory();
        await Expected(first.PostAsJsonAsync("/api/account/register", new { email }), HttpStatusCode.Forbidden);
        await Refresh(first);
        await Expected(first.PostAsJsonAsync("/api/account/register", new { email }), HttpStatusCode.Accepted);
        var token = mailbox.TakeToken(email, "verify");
        await Expected(first.PostAsJsonAsync("/api/account/login", new { email, password }), HttpStatusCode.Unauthorized);
        await Expected(first.PostAsJsonAsync("/api/account/reset-password", new { token, password }), HttpStatusCode.BadRequest);
        await PostSession(first, "/api/account/verify", new { token, password, displayName = "Email fixture" });
        var profile = (await Refresh(first)).GetProperty("member");
        var registeredId = profile.GetProperty("id").GetGuid();
        if (registeredId == memberId || profile.GetProperty("isOwner").GetBoolean())
            throw new Exception("Registration used the wrong account or role.");
        using var fresh = clientFactory();
        await Refresh(fresh);
        await Expected(fresh.PostAsJsonAsync("/api/account/verify", new { token, password }), HttpStatusCode.BadRequest);
        await PostSession(fresh, "/api/account/login", new { email = email.ToUpperInvariant(), password });
        if ((await Refresh(fresh)).GetProperty("member").GetProperty("id").GetGuid() != registeredId)
            throw new Exception("Password login returned the wrong account.");

        using var recovery = clientFactory();
        await Refresh(recovery);
        await Expected(recovery.PostAsJsonAsync("/api/account/forgot-password", new { email = "nobody@example.test" }), HttpStatusCode.Accepted);
        await Expected(recovery.PostAsJsonAsync("/api/account/forgot-password", new { email }), HttpStatusCode.Accepted);
        var reset = mailbox.TakeToken(email, "reset");
        await Expected(recovery.PostAsJsonAsync("/api/account/reset-password", new { token = reset, password = newPassword }), HttpStatusCode.NoContent);
        await Expected(first.GetAsync("/api/collection"), HttpStatusCode.Unauthorized);
        await Expected(fresh.GetAsync("/api/collection"), HttpStatusCode.Unauthorized);
        using var afterReset = clientFactory();
        await Refresh(afterReset);
        await Expected(afterReset.PostAsJsonAsync("/api/account/reset-password", new { token = reset, password }), HttpStatusCode.BadRequest);
        await Expected(afterReset.PostAsJsonAsync("/api/account/login", new { email, password }), HttpStatusCode.Unauthorized);
        await PostSession(afterReset, "/api/account/login", new { email, password = newPassword });

        const string ownerEmail = "legacy-owner@example.test";
        await Expected(existingMember.PostAsJsonAsync("/api/account/enroll", new { email = ownerEmail }), HttpStatusCode.Accepted);
        var enrollment = mailbox.TakeToken(ownerEmail, "verify", enrollment: true);
        await PostSession(existingMember, "/api/account/verify", new { token = enrollment, password });
        var owner = (await Refresh(existingMember)).GetProperty("member");
        if (owner.GetProperty("id").GetGuid() != memberId || !owner.GetProperty("isOwner").GetBoolean())
            throw new Exception("Password enrollment must preserve the existing member's identity and role.");
        await Expected(existingMember.GetAsync("/api/admin/members"), HttpStatusCode.OK);
        return (email, newPassword);
    }

    public static async Task<string> PrepareBrowserSignup(HttpClient client, TestMailbox mailbox)
    {
        const string email = "browser-verification@example.test";
        await Refresh(client);
        await Expected(client.PostAsJsonAsync("/api/account/register", new { email }), HttpStatusCode.Accepted);
        return mailbox.TakeToken(email, "verify");
    }

    private static async Task<JsonElement> Refresh(HttpClient client)
    {
        using var response = await client.GetAsync("/api/account");
        response.EnsureSuccessStatusCode();
        UpdateCookies(client, response);
        var profile = await response.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Remove("X-CSRF-Token");
        client.DefaultRequestHeaders.Add("X-CSRF-Token", profile.GetProperty("csrf").GetString());
        return profile;
    }

    private static async Task PostSession(HttpClient client, string path, object data)
    {
        using var response = await client.PostAsJsonAsync(path, data);
        if (response.StatusCode != HttpStatusCode.NoContent)
            throw new Exception($"Expected a successful session at {path}, got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        UpdateCookies(client, response);
    }

    private static void UpdateCookies(HttpClient client, HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var updates)) return;
        var jar = new Dictionary<string, string>();
        var cookies = client.DefaultRequestHeaders.TryGetValues("Cookie", out var previous)
            ? previous.SelectMany(value => value.Split(';', StringSplitOptions.TrimEntries)) : [];
        foreach (var item in cookies.Concat(updates.Select(header => header.Split(';')[0])))
        {
            var parts = item.Split('=', 2);
            if (parts.Length == 2) jar[parts[0]] = parts[1];
        }
        client.DefaultRequestHeaders.Remove("Cookie");
        client.DefaultRequestHeaders.Add("Cookie", string.Join("; ", jar.Select(pair => pair.Key + "=" + pair.Value)));
    }

    private static async Task Expected(Task<HttpResponseMessage> request, HttpStatusCode status)
    {
        using var response = await request;
        if (response.StatusCode != status)
            throw new Exception($"Expected {status} for {response.RequestMessage?.RequestUri?.AbsolutePath}, got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }
}
