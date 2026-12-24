using System.Globalization;
using Api.Auth;
using Api.Data.Entities;
using Api.Posting;
using Api.Videos;
using Microsoft.AspNetCore.Identity;

namespace Api.Endpoints;

// Videos (SPEC.md Sprint 5): uploads, the uploader's own videos, playback and review. Reading needs a community role; VideoService checks who may upload and review. Detail
// text is fixed per error code, so it never repeats a title or description.
public static class VideoEndpoints
{
    public record StartUploadRequest(
        Guid CommunityId, string? Title, string? Description, string? FileName, string? ContentType, long SizeBytes, bool ConfirmedRights, bool Confirmed = false);
    public record VideoPageResponse(IReadOnlyList<VideoView> Items, string? NextCursor);
    public record VideoQueueResponse(IReadOnlyList<VideoReviewItem> Items, string? NextCursor);
    public record VideoReportsResponse(IReadOnlyList<VideoReportItem> Items, string? NextCursor);
    public record ApproveVideoRequest(DateTimeOffset SubmittedAt, bool KidSafe = false);
    public record ReasonRequest(DateTimeOffset SubmittedAt, string? Reason, string? Note);
    public record RemoveVideoRequest(string? Reason, string? Note);
    public record ReportVideoRequest(string? Reason, string? Note);

    public static RouteGroupBuilder MapVideoEndpoints(this RouteGroupBuilder api)
    {
        var videos = api.MapGroup("/videos").WithTags("Videos").RequireAuthorization(Policies.CommunityMember);
        videos.MapPost("/uploads", StartUpload);
        videos.MapPost("/{videoId:guid}/uploaded", Uploaded);
        videos.MapGet("/mine", Mine);
        videos.MapGet("/{videoId:guid}", Get);
        videos.MapGet("/{videoId:guid}/playback", Playback);
        videos.MapPut("/{videoId:guid}", Edit);
        videos.MapDelete("/{videoId:guid}", Delete);
        videos.MapPost("/{videoId:guid}/report", Report);
        // Views, comments and likes (SPEC.md Sprint 5): likes share the per-person "likes" limit with posts.
        videos.MapPost("/{videoId:guid}/view", RecordView);
        videos.MapGet("/{videoId:guid}/comments", Comments);
        videos.MapPost("/{videoId:guid}/comments", AddComment);
        videos.MapPut("/{videoId:guid}/like", (Guid videoId, HttpContext ctx, UserManager<User> users, VideoEngagementService s, CancellationToken ct) =>
            SetLike(videoId, true, ctx, users, s, ct)).RequireRateLimiting(RateLimitSettings.Likes);
        videos.MapDelete("/{videoId:guid}/like", (Guid videoId, HttpContext ctx, UserManager<User> users, VideoEngagementService s, CancellationToken ct) =>
            SetLike(videoId, false, ctx, users, s, ct)).RequireRateLimiting(RateLimitSettings.Likes);
        // Creators (SPEC.md Sprint 5, "Creator profiles and My videos"). /me/videos is /videos/mine's other name.
        api.MapGet("/creators/{creatorId:guid}", Creator).WithTags("Videos").RequireAuthorization(Policies.CommunityMember);
        var me = api.MapGroup("/me").WithTags("Videos").RequireAuthorization(Policies.CommunityMember);
        me.MapGet("/videos", Mine);
        me.MapPut("/creator-profile", SetBio);
        var comments = api.MapGroup("/video-comments").WithTags("Videos").RequireAuthorization(Policies.CommunityMember);
        comments.MapPut("/{commentId:guid}", EditComment);
        comments.MapDelete("/{commentId:guid}", DeleteComment);
        comments.MapPut("/{commentId:guid}/like", (Guid commentId, HttpContext ctx, UserManager<User> users, VideoEngagementService s, CancellationToken ct) =>
            SetCommentLike(commentId, true, ctx, users, s, ct)).RequireRateLimiting(RateLimitSettings.Likes);
        comments.MapDelete("/{commentId:guid}/like", (Guid commentId, HttpContext ctx, UserManager<User> users, VideoEngagementService s, CancellationToken ct) =>
            SetCommentLike(commentId, false, ctx, users, s, ct)).RequireRateLimiting(RateLimitSettings.Likes);
        // The Parent home feed, "not interested" and blocking a video's creator (SPEC.md, "The video feed").
        api.MapGet("/feed/videos", Feed).WithTags("Videos").RequireAuthorization(Policies.ParentOnly);
        videos.MapPost("/{videoId:guid}/not-interested", NotInterested);
        videos.MapDelete("/{videoId:guid}/not-interested", UndoNotInterested);
        videos.MapPost("/{videoId:guid}/block-creator", BlockCreator);
        api.MapGet("/communities/{communityId:guid}/videos", CommunityVideos).WithTags("Videos").RequireAuthorization(Policies.CommunityMember);

        // The provider's callback: anonymous, checked by its signature instead.
        api.MapPost("/webhooks/video", Webhook).WithTags("Videos").AllowAnonymous();

        var review = api.MapGroup("/moderation/videos").WithTags("Moderation").RequireAuthorization(Policies.ModeratorOnly);
        review.MapGet("", Queue);
        review.MapGet("/{videoId:guid}/playback", ReviewPlayback);
        review.MapPost("/{videoId:guid}/approve", Approve);
        review.MapPost("/{videoId:guid}/reject", Reject);
        review.MapPost("/{videoId:guid}/remove", Remove);
        review.MapPost("/{videoId:guid}/restore", Restore).RequireAuthorization(Policies.AdminOnly);

        var reports = api.MapGroup("/moderation/reports").WithTags("Moderation").RequireAuthorization(Policies.ModeratorOnly);
        reports.MapGet("", Reports);
        reports.MapPost("/{reportId:guid}/dismiss", Dismiss);

        return api;
    }

    // POST /videos/uploads: a one-time upload address for the browser. Rate-limited per day.
    private static async Task<IResult> StartUpload(
        StartUploadRequest request, HttpContext ctx, UserManager<User> users, VideoService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.StartUploadAsync(userId, new VideoUploadInput(
            request.CommunityId, request.Title, request.Description, request.FileName, request.ContentType, request.SizeBytes, request.ConfirmedRights, request.Confirmed), ct);
        return r.Ok ? TypedResults.Created($"/api/v1/videos/{r.Value!.Video.Id}", r.Value) : Problem(r, ctx);
    }

    // POST /videos/{id}/uploaded: the browser's "upload finished". Harmless to repeat.
    private static async Task<IResult> Uploaded(Guid videoId, HttpContext ctx, UserManager<User> users, VideoService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.ConfirmUploadAsync(userId, videoId, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    private static async Task<IResult> Mine(HttpContext ctx, UserManager<User> users, VideoService service, CancellationToken ct, string? cursor = null)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var page = await service.MineAsync(userId, cursor, ct);
        return TypedResults.Ok(new VideoPageResponse(page.Items, page.NextCursor));
    }

    private static async Task<IResult> Get(Guid videoId, HttpContext ctx, UserManager<User> users, VideoService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.GetAsync(userId, videoId, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    // GET /feed/videos?cursor=: never cached (it carries playback links).
    private static async Task<IResult> Feed(HttpContext ctx, UserManager<User> users, VideoFeedService service, CancellationToken ct, string? cursor = null)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.FeedAsync(userId, cursor, ct);
        if (!r.Ok) return Problem(r, ctx);
        ctx.Response.Headers.CacheControl = "no-store";
        return TypedResults.Ok(r.Value);
    }

    private static async Task<IResult> NotInterested(Guid videoId, HttpContext ctx, UserManager<User> users, VideoFeedService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.NotInterestedAsync(userId, videoId, ct);
        return r.Ok ? TypedResults.NoContent() : Problem(r, ctx);
    }

    private static async Task<IResult> UndoNotInterested(Guid videoId, HttpContext ctx, UserManager<User> users, VideoFeedService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        await service.UndoNotInterestedAsync(userId, videoId, ct);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> BlockCreator(Guid videoId, HttpContext ctx, UserManager<User> users, VideoFeedService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.BlockCreatorAsync(userId, videoId, ct);
        return r.Ok ? TypedResults.NoContent() : Problem(r, ctx);
    }

    // GET /videos/{id}/playback: never cached, since the address is a key to the video until it expires.
    private static async Task<IResult> Playback(Guid videoId, HttpContext ctx, UserManager<User> users, PublishingService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        ctx.Response.Headers.CacheControl = "no-store";
        var r = await service.PlaybackAsync(userId, videoId, ct: ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    public const int MaxWebhookBytes = 64 * 1024;

    // POST /webhooks/video: unsigned or wrongly signed → 401; unreadable → 400; too old → 200 and ignored
    // (retrying won't help); the provider unreachable → 503 so it retries; otherwise 200. The body and
    // headers are never logged, only what was decided.
    private static async Task<IResult> Webhook(
        HttpContext ctx, IVideoProvider provider, VideoService service, ILogger<VideoService> log, CancellationToken ct)
    {
        if (ctx.Request.ContentLength > MaxWebhookBytes) return TypedResults.StatusCode(StatusCodes.Status413PayloadTooLarge);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await ctx.Request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxWebhookBytes) return TypedResults.StatusCode(StatusCodes.Status413PayloadTooLarge);
            buffer.Write(chunk, 0, read);
        }

        var result = provider.ReadCallback(name => ctx.Request.Headers.TryGetValue(name, out var v) ? v.ToString() : null, buffer.ToArray());
        switch (result.Check)
        {
            case CallbackCheck.Unsigned or CallbackCheck.BadSignature:
                log.LogWarning("Video callback refused: {Check}", result.Check);
                return TypedResults.Unauthorized();
            case CallbackCheck.Unreadable:
                log.LogWarning("Video callback refused: unreadable");
                return TypedResults.BadRequest();
            case CallbackCheck.TooOld:
                log.LogInformation("Video callback ignored: too old");
                return TypedResults.Ok();
        }
        try
        {
            var acted = await service.HandleCallbackAsync(result.Callback!, ct);
            log.LogInformation("Video callback {Event}: {Outcome}", result.Callback!.Event, acted ? "checked" : "nothing to do");
            return TypedResults.Ok();
        }
        catch (VideoProviderUnavailableException)
        {
            log.LogWarning("Video callback deferred: the video service is unavailable");
            return TypedResults.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    // POST /videos/{id}/report: once per person; repeating changes nothing (204 both times).
    private static async Task<IResult> Report(
        Guid videoId, ReportVideoRequest request, HttpContext ctx, UserManager<User> users, VideoModerationService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.ReportAsync(userId, videoId, request.Reason, request.Note, ct);
        return r.Ok ? TypedResults.NoContent() : Problem(r, ctx);
    }

    private static async Task<IResult> Edit(
        Guid videoId, VideoEditInput input, HttpContext ctx, UserManager<User> users, VideoService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.EditAsync(userId, videoId, input, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    private static async Task<IResult> Creator(
        Guid creatorId, HttpContext ctx, UserManager<User> users, CreatorService service, CancellationToken ct, string? cursor = null)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.GetAsync(userId, creatorId, cursor, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    private static async Task<IResult> SetBio(CreatorBioInput input, HttpContext ctx, UserManager<User> users, CreatorService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.SetBioAsync(userId, input, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    // ---- Views, comments and likes ----

    private static async Task<IResult> RecordView(Guid videoId, HttpContext ctx, UserManager<User> users, VideoEngagementService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.RecordViewAsync(userId, videoId, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    private static async Task<IResult> Comments(
        Guid videoId, HttpContext ctx, UserManager<User> users, VideoEngagementService service, CancellationToken ct, string? cursor = null)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.CommentsAsync(userId, videoId, cursor, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    private static async Task<IResult> AddComment(
        Guid videoId, PostInput input, HttpContext ctx, UserManager<User> users, VideoEngagementService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.AddCommentAsync(userId, videoId, input, ct);
        return r.Ok ? TypedResults.Created($"/api/v1/video-comments/{r.Value!.Id}", r.Value) : Problem(r, ctx);
    }

    private static async Task<IResult> EditComment(
        Guid commentId, PostInput input, HttpContext ctx, UserManager<User> users, VideoEngagementService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.EditCommentAsync(userId, commentId, input, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    private static async Task<IResult> DeleteComment(Guid commentId, HttpContext ctx, UserManager<User> users, VideoEngagementService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.DeleteCommentAsync(userId, commentId, ct);
        return r.Ok ? TypedResults.NoContent() : Problem(r, ctx);
    }

    private static async Task<IResult> SetLike(Guid videoId, bool like, HttpContext ctx, UserManager<User> users, VideoEngagementService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.SetVideoLikeAsync(userId, videoId, like, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    private static async Task<IResult> SetCommentLike(Guid commentId, bool like, HttpContext ctx, UserManager<User> users, VideoEngagementService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.SetCommentLikeAsync(userId, commentId, like, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    // GET /communities/{id}/videos: its published videos, newest first, for members.
    private static async Task<IResult> CommunityVideos(
        Guid communityId, HttpContext ctx, UserManager<User> users, PublishingService service, CancellationToken ct, string? cursor = null)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.CommunityVideosAsync(userId, communityId, cursor, ct);
        return r.Ok ? TypedResults.Ok(new VideoPageResponse(r.Value!.Items, r.Value.NextCursor)) : Problem(r, ctx);
    }

    private static async Task<IResult> Delete(Guid videoId, HttpContext ctx, UserManager<User> users, VideoService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.DeleteAsync(userId, videoId, ct);
        return r.Ok ? TypedResults.NoContent() : Problem(r, ctx);
    }

    private static async Task<IResult> Queue(HttpContext ctx, UserManager<User> users, VideoModerationService service, CancellationToken ct, string? cursor = null)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.QueueAsync(userId, cursor, ct);
        return r.Ok ? TypedResults.Ok(new VideoQueueResponse(r.Value!.Items, r.Value.NextCursor)) : Problem(r, ctx);
    }

    // GET /moderation/videos/{id}/playback: a 15-minute link for a reviewer.
    private static async Task<IResult> ReviewPlayback(Guid videoId, HttpContext ctx, UserManager<User> users, VideoModerationService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        ctx.Response.Headers.CacheControl = "no-store";
        var r = await service.PlaybackAsync(userId, videoId, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    private static async Task<IResult> Approve(
        Guid videoId, ApproveVideoRequest request, HttpContext ctx, UserManager<User> users, VideoModerationService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.ApproveAsync(userId, videoId, request.SubmittedAt, request.KidSafe, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    private static async Task<IResult> Reject(
        Guid videoId, ReasonRequest request, HttpContext ctx, UserManager<User> users, VideoModerationService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.RejectAsync(userId, videoId, request.SubmittedAt, request.Reason, request.Note, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    private static async Task<IResult> Remove(
        Guid videoId, RemoveVideoRequest request, HttpContext ctx, UserManager<User> users, VideoModerationService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.RemoveAsync(userId, videoId, request.Reason, request.Note, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    private static async Task<IResult> Restore(Guid videoId, HttpContext ctx, UserManager<User> users, VideoModerationService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.RestoreAsync(userId, videoId, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    // GET /moderation/reports?type=video: open reports, oldest first. Only videos so far.
    private static async Task<IResult> Reports(
        HttpContext ctx, UserManager<User> users, VideoModerationService service, CancellationToken ct, string? type = null, string? cursor = null)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        if (!string.Equals(type, "video", StringComparison.OrdinalIgnoreCase)) return Problem(new VideoResult<bool>(false, VideoError.ReportTypeNotSupported), ctx);
        var r = await service.OpenReportsAsync(userId, cursor, ct);
        return r.Ok ? TypedResults.Ok(new VideoReportsResponse(r.Value!.Items, r.Value.NextCursor)) : Problem(r, ctx);
    }

    private static async Task<IResult> Dismiss(Guid reportId, HttpContext ctx, UserManager<User> users, VideoModerationService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.DismissReportAsync(userId, reportId, ct);
        return r.Ok ? TypedResults.NoContent() : Problem(r, ctx);
    }

    public static IResult Problem<T>(VideoResult<T> r, HttpContext ctx)
    {
        var error = r.Error!.Value;
        var extensions = new Dictionary<string, object?>();
        if (error == VideoError.RateLimited && r.RetryAfter is { } wait)
        {
            var seconds = (int)Math.Ceiling(wait.TotalSeconds);
            ctx.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
            extensions["retryAfterSeconds"] = seconds;
        }
        if (error == VideoError.PersonalDetailsWarning) extensions["personalDetails"] = r.Details?.Select(d => d.ToString()).ToArray() ?? [];
        // Only the community to join: never the video's title, uploader or anything else.
        if (error == VideoError.NotAMember && r.Join is { } join)
        {
            extensions["communityId"] = join.CommunityId;
            extensions["communityName"] = join.CommunityName;
        }
        return TypedResults.Problem(Detail(error), statusCode: Status(error), title: error.ToString(), extensions: extensions);
    }

    public static int Status(VideoError e) => e switch
    {
        VideoError.TitleEmpty or VideoError.TitleTooLong or VideoError.DescriptionTooLong or VideoError.VideoTypeNotAllowed
            or VideoError.VideoEmpty or VideoError.VideoTooLarge or VideoError.RightsNotConfirmed or VideoError.ReasonTooLong
            or VideoError.ReasonRequired or VideoError.ReasonInvalid or VideoError.NoteRequired or VideoError.NoteTooLong
            or VideoError.CannotReportOwn or VideoError.ReportTypeNotSupported or VideoError.BodyEmpty or VideoError.BodyTooLong
            or VideoError.BioTooLong or VideoError.CursorInvalid
            => StatusCodes.Status400BadRequest,
        VideoError.VideoNotFound or VideoError.CommunityNotFound or VideoError.ReportNotFound or VideoError.CommentNotFound
            or VideoError.ProfileNotFound
            => StatusCodes.Status404NotFound,
        VideoError.NotAwaitingReview or VideoError.ChangedDuringReview or VideoError.UploadNotReceived or VideoError.VideoNotReady
            or VideoError.NotPublished or VideoError.NotRemoved or VideoError.VideoRemoved
            => StatusCodes.Status409Conflict,
        VideoError.ContentBlocked or VideoError.PersonalDetailsWarning => StatusCodes.Status422UnprocessableEntity,
        VideoError.RateLimited => StatusCodes.Status429TooManyRequests,
        VideoError.VideoServiceUnavailable => StatusCodes.Status502BadGateway,
        _ => StatusCodes.Status403Forbidden,
    };

    private static string Detail(VideoError e) => e switch
    {
        VideoError.TitleEmpty => "Give your video a title.",
        VideoError.TitleTooLong => $"Keep the title to {Video.MaxTitleLength} characters or fewer.",
        VideoError.DescriptionTooLong => $"Keep the description to {Video.MaxDescriptionLength:N0} characters or fewer.",
        VideoError.VideoTypeNotAllowed => "Choose an MP4, MOV or WebM video.",
        VideoError.VideoEmpty => "That file is empty. Choose another video.",
        VideoError.VideoTooLarge => "That video is too large. Videos can be up to 1 GB.",
        VideoError.RightsNotConfirmed => "Confirm that you have the right to share this video.",
        VideoError.ReasonTooLong => "Keep the reason to 500 characters or fewer.",
        VideoError.NotACreator => "Only members of The Village's communities can upload videos.",
        VideoError.NotModerator => "Only Moderators and Admins can do this.",
        VideoError.CannotReviewOwn => "You can't review your own video.",
        VideoError.VideoNotFound => "This video isn't available.",
        VideoError.NotAwaitingReview => "This video isn't waiting for review any more.",
        VideoError.ChangedDuringReview => "This video changed while you were reviewing it. Look at it again.",
        VideoError.UploadNotReceived => "We didn't receive your video. Try uploading it again.",
        VideoError.AccountSuspended => "Your account is suspended, so you can't upload right now.",
        VideoError.EmailUnverified => "Verify your email address to upload videos.",
        VideoError.HouseRulesNotAccepted => "Read and accept the house rules to upload videos.",
        VideoError.ContentBlocked => "This can't be posted because it breaks the house rules.",
        VideoError.PersonalDetailsWarning => "The title or description looks like it includes personal details (a phone number, email or address). Upload anyway?",
        VideoError.RateLimited => "You've reached today's upload limit. Try again later.",
        VideoError.VideoServiceUnavailable => "Video uploads aren't working right now. Try again later.",
        VideoError.VideoNotReady => "This video is still processing. Try again in a few minutes.",
        VideoError.CommunityNotFound => "That community isn't available.",
        VideoError.NotAMember => "Join this community to see and share its videos.",
        VideoError.KidSafeAdminOnly => "Only Admins can mark a video kid-safe.",
        VideoError.NotAdmin => "Only Admins can do this.",
        VideoError.ReasonRequired => "Choose a reason.",
        VideoError.ReasonInvalid => "Choose one of the reasons in the list.",
        VideoError.NoteRequired => "Add a short note explaining the reason.",
        VideoError.NoteTooLong => "Keep the note to 500 characters or fewer.",
        VideoError.NotPublished => "Only a published video can be removed.",
        VideoError.NotRemoved => "This video isn't removed.",
        VideoError.CannotReportOwn => "You can't report your own video.",
        VideoError.CommentNotFound => "This comment isn't available.",
        VideoError.NotAuthor => "Only the person who wrote this can change it.",
        VideoError.BodyEmpty => "Write something first.",
        VideoError.BodyTooLong => "Keep it to 1,000 characters or fewer.",
        VideoError.ProfileNotFound => "This profile isn't available.",
        VideoError.VideoRemoved => "This video was removed by a moderator, so it can't be changed.",
        VideoError.BioTooLong => "Keep your bio to 200 characters or fewer.",
        VideoError.CursorInvalid => "This feed page has expired. Start again from the top.",
        VideoError.CannotBlockSelf => "You can't block yourself.",
        VideoError.ReportNotFound => "This report isn't open any more.",
        VideoError.ReportTypeNotSupported => "Only video reports can be listed here so far.",
        _ => "This can't be done.",
    };
}
