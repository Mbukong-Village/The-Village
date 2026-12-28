namespace Api.Email;

// Email:Provider picks who sends verification and reset emails:
// - "Log" (default): LogEmailSender writes the links to the log in Development and sends nothing.
// - "Azure": AzureEmailSender sends through Azure Communication Services Email. It needs FromAddress
//   (a sender on a domain linked to the resource, e.g. DoNotReply@<id>.azurecomm.net) and either
//   Endpoint (https; the app's managed identity) or ConnectionString (a secret: env var or Key Vault only).
public class EmailSettings
{
    public const string Log = "Log";
    public const string Azure = "Azure";

    public string Provider { get; set; } = Log;
    public string FromAddress { get; set; } = "";
    public string? Endpoint { get; set; }
    public string? ConnectionString { get; set; }
}
