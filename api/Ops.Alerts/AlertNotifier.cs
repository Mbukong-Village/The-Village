namespace Ops.Alerts;

public enum AlertLevel { Critical, Warning, Resolved }

// What an alert says. Never personal data: no names, emails, content or ids of people (SPEC.md Sprint 12,
// "Operations"). Link is the Operations page or a runbook.
public record AlertMessage(AlertLevel Level, string Title, string Body, string? Link = null);

// The only code that sends alerts to the phone. Throws AlertSendFailedException when it can't; callers
// keep the alert and retry (the API's alert checker each minute, the watchdog on its next check).
public interface IAlertNotifier
{
    Task SendAsync(AlertMessage message, CancellationToken ct = default);
}

public class AlertSendFailedException(string message, Exception? inner = null) : Exception(message, inner);
