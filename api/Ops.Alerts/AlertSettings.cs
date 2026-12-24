using System.Text.RegularExpressions;

namespace Ops.Alerts;

// Config section "Alerts". The ntfy token comes only from the environment variable Alerts__Ntfy__Token.
public class AlertSettings
{
    public const string SectionName = "Alerts";

    // "Fake" (tests, and anyone without ntfy: alerts show on the Operations page only) or "Ntfy".
    public string Provider { get; set; } = "Fake";
    public NtfySettings Ntfy { get; set; } = new();
}

public partial class NtfySettings
{
    public string Url { get; set; } = "";
    public string Topic { get; set; } = "village-alerts";
    public string Token { get; set; } = "";

    [GeneratedRegex("^[-_A-Za-z0-9]{1,64}$")]
    private static partial Regex TopicPattern();

    // Stops startup with a clear message. Never repeats the token.
    public void Validate()
    {
        if (!Uri.TryCreate(Url, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("Alerts:Ntfy:Url must be the ntfy server's http(s) address, e.g. http://localhost:8091.");
        if (!TopicPattern().IsMatch(Topic))
            throw new InvalidOperationException("Alerts:Ntfy:Topic must be 1-64 letters, digits, '-' or '_'.");
        if (string.IsNullOrWhiteSpace(Token))
            throw new InvalidOperationException("Set the ntfy access token in the environment variable Alerts__Ntfy__Token.");
    }
}
