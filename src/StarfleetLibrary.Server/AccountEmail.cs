using System.Net;
using Azure.Communication.Email;

namespace StarfleetLibrary.Server;

internal static class AccountEmail
{
    public static EmailContent Create(string purpose, string origin, string token)
    {
        var (subject, heading, introduction, button, validity, action) = purpose switch
        {
            "signup" => ("Verify your Starfleet Library email", "Verify your email",
                "Verify your email address and choose a password to create your library account.",
                "Verify email and set password", "two hours", "verify"),
            "enroll" => ("Set up your Starfleet Library password", "Set up your library password",
                "To keep your existing collection, open this link in the same browser where you started account setup, then choose a password.",
                "Set up my password", "two hours", "verify"),
            "reset" => ("Reset your Starfleet Library password", "Reset your password",
                "Use this link to choose a new password for your library account.",
                "Reset my password", "30 minutes", "reset"),
            _ => throw new ArgumentOutOfRangeException(nameof(purpose))
        };
        var link = $"{origin}/?auth={action}#token={Uri.EscapeDataString(token)}";
        var expires = $"This link expires in {validity}.";
        const string ignore = "If you didn’t request this email, you can ignore it.";
        var text = $"""
            Starfleet Library

            {heading}

            {introduction}

            {link}

            {expires} {ignore}
            """;
        var href = WebUtility.HtmlEncode(link);
        var logo = WebUtility.HtmlEncode($"{origin}/email/starfleet-library.png");
        var html = $"""
            <!doctype html>
            <html lang="en">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <title>{WebUtility.HtmlEncode(subject)}</title>
            </head>
            <body style="margin:0;padding:0;background-color:#f5f5f2;color:#1c2938;font-family:'Segoe UI',Arial,sans-serif">
              <table role="presentation" width="100%" cellspacing="0" cellpadding="0" bgcolor="#f5f5f2">
                <tr><td align="center" style="padding:24px 12px">
                  <!--[if mso]><table role="presentation" width="520" cellspacing="0" cellpadding="0"><tr><td><![endif]-->
                  <table role="presentation" width="100%" cellspacing="0" cellpadding="0" bgcolor="#ffffff" style="max-width:520px;border:1px solid #dce1e2;border-collapse:collapse">
                    <tr><td bgcolor="#142338" style="padding:16px 24px;border-bottom:3px solid #e6bc66">
                      <table role="presentation" cellspacing="0" cellpadding="0"><tr>
                        <td width="64"><img src="{logo}" alt="" width="56" height="56" style="display:block;border:0"></td>
                        <td style="padding-left:8px;font-size:17px;line-height:24px;font-weight:bold;letter-spacing:1.5px;color:#ffffff">STARFLEET LIBRARY</td>
                      </tr></table>
                    </td></tr>
                    <tr><td style="padding:28px 24px">
                      <h1 style="margin:0 0 14px;font-size:26px;line-height:32px;color:#142338">{WebUtility.HtmlEncode(heading)}</h1>
                      <p style="margin:0 0 22px;font-size:16px;line-height:24px">{WebUtility.HtmlEncode(introduction)}</p>
                      <table role="presentation" cellspacing="0" cellpadding="0"><tr>
                        <td bgcolor="#e6bc66" style="mso-padding-alt:12px 18px"><a href="{href}" style="display:inline-block;padding:12px 18px;color:#211b10;font-size:16px;line-height:20px;font-weight:bold;text-decoration:none">{WebUtility.HtmlEncode(button)}</a></td>
                      </tr></table>
                      <p style="margin:16px 0 24px;font-size:14px;line-height:20px;color:#475467">{expires}</p>
                      <p style="margin:0 0 6px;font-size:14px;line-height:20px">You can also copy this link into your browser.</p>
                      <p style="margin:0;font-size:13px;line-height:20px;word-break:break-all;overflow-wrap:anywhere"><a href="{href}" style="color:#735112">{href}</a></p>
                    </td></tr>
                    <tr><td bgcolor="#f0f1ed" style="padding:14px 24px;border-top:1px solid #dce1e2;font-size:13px;line-height:20px;color:#475467">{ignore}</td></tr>
                  </table>
                  <!--[if mso]></td></tr></table><![endif]-->
                </td></tr>
              </table>
            </body>
            </html>
            """;
        return new EmailContent(subject) { PlainText = text, Html = html };
    }
}
