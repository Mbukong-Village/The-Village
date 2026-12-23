namespace Api.Calls;

// The "Calls" config section (SPEC.md Sprint 6).
public class CallSettings
{
    // Which ICallProvider runs: "Fake" (development and tests: no Azure) or "Acs".
    public string Provider { get; set; } = "Fake";
    // How long a join token works: 60 minutes is the shortest the service allows.
    public int TokenMinutes { get; set; } = 60;
    public AcsCallSettings Acs { get; set; } = new();
}

// Azure Communication Services. The connection string holds the resource's access key: set it only as
// an environment variable (Calls__Acs__ConnectionString), never in appsettings or code.
public class AcsCallSettings
{
    // "endpoint=https://<resource>.communication.azure.com/;accesskey=<base64 key>"
    public string ConnectionString { get; set; } = "";
    public string IdentityApiVersion { get; set; } = "2023-10-01";
    public string RoomsApiVersion { get; set; } = "2024-04-15";
}
