using System.Collections.Concurrent;
using System.Globalization;
using Api.Auth;
using Microsoft.Extensions.Options;

namespace Api.Videos;

/*
 * Development only: a stand-in for Bunny Stream's tus upload endpoint, so the web app can upload a
 * real file on a laptop. It speaks just the tus 1.0 core the web client uses (create with POST, HEAD
 * for how much arrived, PATCH to add bytes), checks the upload headers FakeVideoProvider signed, keeps
 * the progress in memory and throws the bytes away. When the last byte arrives the fake video is
 * "processing", then ready a moment later (Video:FakeProcessingSeconds), as Bunny would be.
 * Mapped only with the Fake provider, Video:FakeUploadUrl set, in Development (see Program.cs).
 */
public static class FakeTusEndpoints
{
    public const string Path = "/dev/tusupload";
    public const string CorsPolicy = "FakeTus";
    private const string TusVersion = "1.0.0";

    private sealed class Upload(long length)
    {
        public long Length { get; } = length;
        public long Offset;
    }

    private static readonly ConcurrentDictionary<string, Upload> Uploads = new();

    // The web app's origins may use it without cookies, and read the tus answers.
    public static IServiceCollection AddFakeTusUploads(this IServiceCollection services, IConfiguration config)
    {
        var origins = config.GetSection("Cors").Get<CorsSettings>()?.AllowedOrigins ?? [];
        return services.AddCors(o => o.AddPolicy(CorsPolicy, p => p
            .WithOrigins(origins)
            .AllowAnyHeader()
            .WithMethods("POST", "HEAD", "PATCH")
            .WithExposedHeaders("Location", "Upload-Offset", "Upload-Length", "Tus-Resumable")));
    }

    public static RouteGroupBuilder MapFakeTusEndpoints(this RouteGroupBuilder api)
    {
        var tus = api.MapGroup(Path).AllowAnonymous().RequireCors(CorsPolicy);
        tus.MapPost("", Create);
        tus.MapMethods("/{id}", ["HEAD"], Status);
        tus.MapPatch("/{id}", Append);
        return api;
    }

    // The signed headers must be for this video, unexpired, and the video must still be waiting for its file.
    private static bool Allowed(HttpRequest req, FakeVideoProvider provider, string videoId) =>
        req.Headers["VideoId"].ToString() == videoId
        && provider.IsValidUpload(videoId, req.Headers["AuthorizationExpire"], req.Headers["AuthorizationSignature"]);

    private static IResult Create(HttpContext ctx, FakeVideoProvider provider, IOptions<VideoSettings> settings)
    {
        var req = ctx.Request;
        ctx.Response.Headers["Tus-Resumable"] = TusVersion;
        var id = req.Headers["VideoId"].ToString();
        if (!Allowed(req, provider, id)) return Results.StatusCode(StatusCodes.Status401Unauthorized);
        if (provider.StateOf(id) != ProviderState.AwaitingUpload) return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (!long.TryParse(req.Headers["Upload-Length"], NumberStyles.None, CultureInfo.InvariantCulture, out var length) || length <= 0)
            return Results.StatusCode(StatusCodes.Status400BadRequest);
        if (length > settings.Value.MaxSizeBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        Uploads[id] = new Upload(length);
        ctx.Response.Headers.Location = $"{req.Scheme}://{req.Host}{req.PathBase}{req.Path}/{Uri.EscapeDataString(id)}";
        return Results.StatusCode(StatusCodes.Status201Created);
    }

    private static IResult Status(HttpContext ctx, string id, FakeVideoProvider provider)
    {
        ctx.Response.Headers["Tus-Resumable"] = TusVersion;
        ctx.Response.Headers.CacheControl = "no-store";
        if (!Allowed(ctx.Request, provider, id)) return Results.StatusCode(StatusCodes.Status401Unauthorized);
        if (!Uploads.TryGetValue(id, out var upload)) return Results.NotFound();
        ctx.Response.Headers["Upload-Offset"] = Interlocked.Read(ref upload.Offset).ToString(CultureInfo.InvariantCulture);
        ctx.Response.Headers["Upload-Length"] = upload.Length.ToString(CultureInfo.InvariantCulture);
        return Results.Ok();
    }

    private static async Task<IResult> Append(
        HttpContext ctx, string id, FakeVideoProvider provider, IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        var req = ctx.Request;
        ctx.Response.Headers["Tus-Resumable"] = TusVersion;
        if (!Allowed(req, provider, id)) return Results.StatusCode(StatusCodes.Status401Unauthorized);
        if (!Uploads.TryGetValue(id, out var upload)) return Results.NotFound();
        if (req.ContentType != "application/offset+octet-stream") return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        if (!long.TryParse(req.Headers["Upload-Offset"], NumberStyles.None, CultureInfo.InvariantCulture, out var offset)
            || offset != Interlocked.Read(ref upload.Offset)) return Results.StatusCode(StatusCodes.Status409Conflict);

        // Count the bytes (and throw them away); stop at the declared length.
        var buffer = new byte[81920];
        long received = 0;
        int read;
        while ((read = await req.Body.ReadAsync(buffer, ct)) > 0)
        {
            received += read;
            if (offset + received > upload.Length) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }
        var now = Interlocked.Add(ref upload.Offset, received);
        ctx.Response.Headers["Upload-Offset"] = now.ToString(CultureInfo.InvariantCulture);

        if (now == upload.Length && Uploads.TryRemove(id, out _))
        {
            provider.MarkUploaded(id);
            var delay = TimeSpan.FromSeconds(config.GetValue("Video:FakeProcessingSeconds", 3.0));
            var size = upload.Length;
            _ = Task.Run(async () =>
            {
                if (delay > TimeSpan.Zero) await Task.Delay(delay, time);
                if (provider.StateOf(id) == ProviderState.Processing) provider.MarkReady(id, sizeBytes: size);
            });
        }
        return Results.NoContent();
    }
}
