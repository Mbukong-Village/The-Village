using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ops.Alerts;

/*
 * Publishes to an ntfy server (https://docs.ntfy.sh/publish/): one JSON POST to the server's root with the
 * topic, title, message, priority, tags and click link, authorised by an access token. Critical alerts are
 * priority 5 ("urgent": the phone sounds even on Do Not Disturb if the ntfy app is allowed to).
 * Logs only the outcome and status code: never the title, body, topic or token.
 */
public class NtfyAlertNotifier : IAlertNotifier
{
    public const string HttpClientName = "ntfy";
    // ntfy's message limit is 4,096 bytes; titles stay short.
    public const int MaxTitleLength = 120;
    public const int MaxBodyLength = 2000;

    private readonly IHttpClientFactory _http;
    private readonly NtfySettings _settings;
    private readonly ILogger<NtfyAlertNotifier> _log;

    public NtfyAlertNotifier(IHttpClientFactory http, IOptions<AlertSettings> settings, ILogger<NtfyAlertNotifier> log)
    {
        _http = http;
        _settings = settings.Value.Ntfy;
        _settings.Validate();
        _log = log;
    }

    public static int PriorityFor(AlertLevel level) => level == AlertLevel.Critical ? 5 : 3;

    public static string[] TagsFor(AlertLevel level) => level switch
    {
        AlertLevel.Critical => ["rotating_light"],
        AlertLevel.Warning => ["warning"],
        _ => ["white_check_mark"],
    };

    public async Task SendAsync(AlertMessage message, CancellationToken ct = default)
    {
        var title = Cut(message.Level == AlertLevel.Resolved ? $"Resolved: {message.Title}" : message.Title, MaxTitleLength);
        var payload = new NtfyPayload(_settings.Topic, title, Cut(message.Body, MaxBodyLength), PriorityFor(message.Level),
            TagsFor(message.Level), message.Link);

        using var request = new HttpRequestMessage(HttpMethod.Post, _settings.Url.TrimEnd('/') + "/")
        {
            // Source-generated JSON: works in trimmed or AOT builds too (the watchdog may be one).
            Content = JsonContent.Create(payload, NtfyJson.Default.NtfyPayload),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.Token);

        HttpResponseMessage response;
        try
        {
            response = await _http.CreateClient(HttpClientName).SendAsync(request, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _log.LogWarning("ntfy publish failed: {Error}", e.GetType().Name);
            throw new AlertSendFailedException("The ntfy server couldn't be reached.", e);
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                _log.LogWarning("ntfy publish failed: {Status}", (int)response.StatusCode);
                throw new AlertSendFailedException($"The ntfy server answered {(int)response.StatusCode}.");
            }
        }
        _log.LogInformation("ntfy publish ok: {Level}", message.Level);
    }

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}

public record NtfyPayload(string Topic, string Title, string Message, int Priority, string[] Tags, string? Click);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(NtfyPayload))]
internal partial class NtfyJson : JsonSerializerContext;
