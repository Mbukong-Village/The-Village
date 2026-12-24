using Api.Data.Entities;
using Microsoft.AspNetCore.Identity;

namespace Api.Auth;

// Temporary stand-in for Azure Communication Services: writes the links to the log.
// The links contain live tokens, so this must be replaced before any real users exist.
public class LogEmailSender(ILogger<LogEmailSender> logger) : IEmailSender<User>
{
    public Task SendConfirmationLinkAsync(User user, string email, string confirmationLink)
    {
        logger.LogWarning("[DEV EMAIL] Verify email for {Email}: {Link}", email, confirmationLink);
        return Task.CompletedTask;
    }

    public Task SendPasswordResetLinkAsync(User user, string email, string resetLink)
    {
        logger.LogWarning("[DEV EMAIL] Password reset for {Email}: {Link}", email, resetLink);
        return Task.CompletedTask;
    }

    public Task SendPasswordResetCodeAsync(User user, string email, string resetCode)
    {
        logger.LogWarning("[DEV EMAIL] Password reset code for {Email}: {Code}", email, resetCode);
        return Task.CompletedTask;
    }
}
