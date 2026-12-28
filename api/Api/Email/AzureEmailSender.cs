using Api.Data.Entities;
using Azure;
using Azure.Communication.Email;
using Azure.Core;
using Azure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Api.Email;

// Sends verification and reset emails through Azure Communication Services Email (Email:Provider=Azure).
// Hands the message over and returns (WaitUntil.Started). A refused send is logged with the user id and
// the service's error code only, never the address, link or code, and isn't thrown: the caller's answer
// (e.g. forgot-password's) must not depend on it.
public class AzureEmailSender : IEmailSender<User>
{
    private readonly EmailClient _client;
    private readonly string _from;
    private readonly ILogger<AzureEmailSender> _log;

    public AzureEmailSender(IOptions<EmailSettings> options, ILogger<AzureEmailSender> log,
        EmailClientOptions? clientOptions = null, TokenCredential? credential = null)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.FromAddress))
            throw new InvalidOperationException("Email:Provider=Azure needs Email:FromAddress.");
        clientOptions ??= new EmailClientOptions();
        if (!string.IsNullOrWhiteSpace(settings.ConnectionString))
            _client = new EmailClient(settings.ConnectionString, clientOptions);
        else if (Uri.TryCreate(settings.Endpoint, UriKind.Absolute, out var endpoint) && endpoint.Scheme == Uri.UriSchemeHttps)
            _client = new EmailClient(endpoint, credential ?? new DefaultAzureCredential(), clientOptions);
        else
            throw new InvalidOperationException("Email:Provider=Azure needs Email:Endpoint (https) or Email__ConnectionString.");
        _from = settings.FromAddress.Trim();
        _log = log;
    }

    public Task SendConfirmationLinkAsync(User user, string email, string confirmationLink) =>
        SendAsync(user, email, EmailText.Verify(confirmationLink), "verify");

    public Task SendPasswordResetLinkAsync(User user, string email, string resetLink) =>
        SendAsync(user, email, EmailText.ResetLink(resetLink), "reset");

    public Task SendPasswordResetCodeAsync(User user, string email, string resetCode) =>
        SendAsync(user, email, EmailText.ResetCode(resetCode), "reset-code");

    private async Task SendAsync(User user, string to, EmailBody body, string kind)
    {
        var message = new EmailMessage(_from, to, new EmailContent(body.Subject) { PlainText = body.PlainText, Html = body.Html });
        try
        {
            var operation = await _client.SendAsync(WaitUntil.Started, message);
            _log.LogInformation("Email {Kind} for user {UserId} handed to Azure (operation {OperationId})", kind, user.Id, operation.Id);
        }
        catch (RequestFailedException e)
        {
            _log.LogError("Email {Kind} for user {UserId} was refused by Azure: {Status} {Code}", kind, user.Id, e.Status, e.ErrorCode);
        }
        catch (AuthenticationFailedException)
        {
            _log.LogError("Email {Kind} for user {UserId} wasn't sent: the app couldn't sign in to Azure", kind, user.Id);
        }
    }
}
