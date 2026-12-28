using System.Net;

namespace Api.Email;

// The words of the emails The Village sends. Pure: tested without sending anything.
public record EmailBody(string Subject, string PlainText, string Html);

public static class EmailText
{
    public static EmailBody Verify(string link) => Build(
        "Confirm your email for The Village",
        "Welcome to The Village. Confirm this is your email address to finish setting up your account.",
        "Confirm my email", link,
        "If you didn't sign up, you can ignore this email.");

    public static EmailBody ResetLink(string link) => Build(
        "Choose a new password for The Village",
        "Someone asked to reset the password for your Village account. Use this link to choose a new one. It works once and expires soon.",
        "Choose a new password", link,
        "If you didn't ask for this, you can ignore this email: your password stays the same.");

    public static EmailBody ResetCode(string code) => new(
        "Your Village password reset code",
        $"Your code to reset your Village password is {code}. It works once and expires soon.\n\nIf you didn't ask for this, you can ignore this email.",
        Page($"<p>Your code to reset your Village password is <strong>{WebUtility.HtmlEncode(code)}</strong>. It works once and expires soon.</p>" +
             "<p>If you didn't ask for this, you can ignore this email.</p>"));

    private static EmailBody Build(string subject, string intro, string action, string link, string ignore) => new(
        subject,
        $"{intro}\n\n{action}: {link}\n\n{ignore}",
        Page($"<p>{WebUtility.HtmlEncode(intro)}</p>" +
             $"<p><a href=\"{WebUtility.HtmlEncode(link)}\">{WebUtility.HtmlEncode(action)}</a></p>" +
             $"<p>{WebUtility.HtmlEncode(ignore)}</p>"));

    private static string Page(string body) =>
        "<!DOCTYPE html><html><body style=\"font-family: sans-serif; line-height: 1.5; color: #111;\">" + body +
        "<p style=\"color: #555;\">The Village</p></body></html>";
}
