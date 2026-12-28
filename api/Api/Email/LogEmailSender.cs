using Api.Data.Entities;
using Microsoft.AspNetCore.Identity;

namespace Api.Email;

// Email:Provider=Log (the default): nothing is sent. In Development the links are written to the log so
// you can follow them; anywhere else only a warning is (the links carry live tokens, so they never go
// into production logs). Set Email:Provider=Azure for real emails.
public class LogEmailSender(ILogger<LogEmailSender> logger, IHostEnvironment env) : IEmailSender<User>
{
    public Task SendConfirmationLinkAsync(User user, string email, string confirmationLink) =>
        Write(user, "Verify email", email, confirmationLink);

    public Task SendPasswordResetLinkAsync(User user, string email, string resetLink) =>
        Write(user, "Password reset", email, resetLink);

    public Task SendPasswordResetCodeAsync(User user, string email, string resetCode) =>
        Write(user, "Password reset code", email, resetCode);

    private Task Write(User user, string kind, string email, string link)
    {
        if (env.IsDevelopment())
            logger.LogWarning("[DEV EMAIL] {Kind} for {Email}: {Link}", kind, email, link);
        else
            logger.LogWarning("{Kind} email for user {UserId} was not sent: Email:Provider is Log. Set it to Azure.", kind, user.Id);
        return Task.CompletedTask;
    }
}
