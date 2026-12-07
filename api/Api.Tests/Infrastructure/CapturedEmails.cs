using System.Collections.Concurrent;
using Api.Data.Entities;
using Microsoft.AspNetCore.Identity;

namespace Api.Tests.Infrastructure;

// Replaces the log-based email sender so tests can follow verification and reset links.
public class CapturedEmails : IEmailSender<User>
{
    public ConcurrentDictionary<string, string> VerifyLinks { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentDictionary<string, string> ResetLinks { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Task SendConfirmationLinkAsync(User user, string email, string confirmationLink)
    {
        VerifyLinks[email] = confirmationLink;
        return Task.CompletedTask;
    }

    public Task SendPasswordResetLinkAsync(User user, string email, string resetLink)
    {
        ResetLinks[email] = resetLink;
        return Task.CompletedTask;
    }

    public Task SendPasswordResetCodeAsync(User user, string email, string resetCode) => Task.CompletedTask;
}
