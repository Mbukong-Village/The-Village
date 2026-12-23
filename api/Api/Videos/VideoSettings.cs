namespace Api.Videos;

// The "Video" config section (SPEC.md Sprint 5, "Limits").
public class VideoSettings
{
    // Which IVideoProvider runs: "Fake" (development and tests) or "Bunny".
    public string Provider { get; set; } = "Fake";
    public long MaxSizeBytes { get; set; } = 1024L * 1024 * 1024;
    public int MaxDurationSeconds { get; set; } = 360;
    // How long an upload authorization works. Bunny recommends at least an hour; an unfinished upload
    // can be resumed until then.
    public int UploadLinkMinutes { get; set; } = 120;
    // How long a playback address works.
    public int PlaybackMinutes { get; set; } = 60;
    // The feed ranks only this many of the newest eligible videos (SPEC.md, "The video feed", Q15).
    public int FeedPoolSize { get; set; } = 500;
    // The hourly check that tells Admins when the review queue has stalled (tests turn it off).
    public bool QueueAlertEnabled { get; set; } = true;
    // The daily cleanup of stuck uploads and leftover provider copies (tests turn it off).
    public bool CleanupScheduleEnabled { get; set; } = true;
    public TimeOnly CleanupRunAtUtc { get; set; } = new(3, 0);
    public BunnyVideoSettings Bunny { get; set; } = new();
}

// Bunny Stream. ApiKey, TokenKey and WebhookKey are secrets: set them only as environment variables
// (Video__Bunny__ApiKey and so on), never in appsettings or code.
public class BunnyVideoSettings
{
    // The Stream library's id (a number).
    public string LibraryId { get; set; } = "";
    // The library's API key (Stream library > API). Signs upload authorizations; never sent to browsers.
    public string ApiKey { get; set; } = "";
    // The library's CDN "URL Token Authentication Key" (Pull Zone > Security > Token Authentication).
    public string TokenKey { get; set; } = "";
    // The library's read-only API key (Stream library > API): Bunny signs its webhook with it.
    public string WebhookKey { get; set; } = "";
    // The library's CDN hostname, e.g. vz-12345678-abc.b-cdn.net.
    public string CdnHostname { get; set; } = "";
    public string ApiBaseUrl { get; set; } = "https://video.bunnycdn.com";
    public string TusUploadUrl { get; set; } = "https://video.bunnycdn.com/tusupload";
}
