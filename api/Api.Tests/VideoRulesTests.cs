using Api.Data.Entities;
using Api.Videos;

namespace Api.Tests;

// Pure unit tests of the video rules (SPEC.md Sprint 5): no database.
public class VideoRulesTests
{
    private const long Max = 200L * 1024 * 1024;
    private const int MaxSeconds = 600;

    // ---- File checks ----

    [Theory]
    [InlineData("clip.mp4", "video/mp4")]
    [InlineData("Clip.MOV", "video/quicktime")]
    [InlineData("clip.webm", "video/webm; codecs=vp9")]
    public void File_AllowedTypes(string name, string type) => Assert.Null(VideoRules.CheckFile(name, type, 1000, Max));

    [Theory]
    [InlineData("clip.avi", "video/x-msvideo")]
    [InlineData("clip.mp4", "video/webm")]       // extension and type disagree
    [InlineData("clip.mp4.exe", "video/mp4")]
    [InlineData("clip", "video/mp4")]
    [InlineData(null, "video/mp4")]
    [InlineData("clip.mp4", null)]
    public void File_OtherTypes_AreRefused(string? name, string? type) =>
        Assert.Equal(VideoError.VideoTypeNotAllowed, VideoRules.CheckFile(name, type, 1000, Max));

    [Fact]
    public void File_Size_UpToTheLimit()
    {
        Assert.Null(VideoRules.CheckFile("a.mp4", "video/mp4", Max, Max));
        Assert.Equal(VideoError.VideoTooLarge, VideoRules.CheckFile("a.mp4", "video/mp4", Max + 1, Max));
        Assert.Equal(VideoError.VideoEmpty, VideoRules.CheckFile("a.mp4", "video/mp4", 0, Max));
    }

    // ---- Status moves ----

    [Theory]
    [InlineData(VideoStatus.Draft, VideoEvent.UploadConfirmed, VideoStatus.Uploaded)]
    [InlineData(VideoStatus.Draft, VideoEvent.ProcessingStarted, VideoStatus.Processing)]
    [InlineData(VideoStatus.Uploaded, VideoEvent.ProcessingStarted, VideoStatus.Processing)]
    [InlineData(VideoStatus.Draft, VideoEvent.Ready, VideoStatus.PendingReview)] // callback before the browser
    [InlineData(VideoStatus.Uploaded, VideoEvent.Ready, VideoStatus.PendingReview)]
    [InlineData(VideoStatus.Processing, VideoEvent.Ready, VideoStatus.PendingReview)]
    [InlineData(VideoStatus.Processing, VideoEvent.Failed, VideoStatus.Rejected)]     // refused by processing
    [InlineData(VideoStatus.Draft, VideoEvent.Failed, VideoStatus.Rejected)]
    [InlineData(VideoStatus.Draft, VideoEvent.UploadExpired, VideoStatus.Failed)]
    [InlineData(VideoStatus.PendingReview, VideoEvent.Approved, VideoStatus.Published)]
    [InlineData(VideoStatus.PendingReview, VideoEvent.Rejected, VideoStatus.Rejected)]
    public void Moves_ThatAreAllowed(VideoStatus from, VideoEvent e, VideoStatus to) => Assert.Equal(to, VideoRules.Next(from, e));

    [Theory]
    [InlineData(VideoStatus.Uploaded, VideoEvent.UploadConfirmed)]       // the browser says "finished" twice
    [InlineData(VideoStatus.Processing, VideoEvent.UploadConfirmed)]
    [InlineData(VideoStatus.Processing, VideoEvent.ProcessingStarted)]
    [InlineData(VideoStatus.PendingReview, VideoEvent.Ready)]            // the same callback again
    [InlineData(VideoStatus.Published, VideoEvent.Ready)]
    [InlineData(VideoStatus.Rejected, VideoEvent.Ready)]
    [InlineData(VideoStatus.Failed, VideoEvent.Ready)]                   // ready after failed
    [InlineData(VideoStatus.PendingReview, VideoEvent.Failed)]           // failed after ready
    [InlineData(VideoStatus.Failed, VideoEvent.Failed)]
    [InlineData(VideoStatus.Uploaded, VideoEvent.UploadExpired)]         // the file arrived in time
    [InlineData(VideoStatus.Processing, VideoEvent.Approved)]            // not reviewable yet
    [InlineData(VideoStatus.Published, VideoEvent.Approved)]
    [InlineData(VideoStatus.Published, VideoEvent.Rejected)]
    [InlineData(VideoStatus.Rejected, VideoEvent.Approved)]
    public void Moves_ThatChangeNothing(VideoStatus from, VideoEvent e) => Assert.Null(VideoRules.Next(from, e));

    [Fact]
    public void FinalStatuses_AcceptNoEventAtAll()
    {
        foreach (var status in new[] { VideoStatus.Published, VideoStatus.Rejected, VideoStatus.Failed })
            foreach (var e in Enum.GetValues<VideoEvent>())
                Assert.Null(VideoRules.Next(status, e));
    }

    // ---- The provider has finished ----

    [Fact]
    public void Processed_Ready_GoesToReview() =>
        Assert.Equal(new ProcessedOutcome(VideoStatus.PendingReview, null),
            VideoRules.OnProcessed(VideoStatus.Processing, new("v1", ProviderState.Ready, 30, 1000), Max, MaxSeconds));

    [Theory]
    [InlineData(ProviderState.NotFound)]
    [InlineData(ProviderState.AwaitingUpload)]
    [InlineData(ProviderState.Uploaded)]
    [InlineData(ProviderState.Processing)]
    public void Processed_NotFinishedYet_ChangesNothing(ProviderState state) =>
        Assert.Null(VideoRules.OnProcessed(VideoStatus.Processing, new("v1", state), Max, MaxSeconds));

    [Fact]
    public void Processed_Repeat_ChangesNothing() =>
        Assert.Null(VideoRules.OnProcessed(VideoStatus.PendingReview, new("v1", ProviderState.Ready, 30, 1000), Max, MaxSeconds));

    [Fact]
    public void Processed_Failed_KeepsTheReason_OrSaysProcessingFailed()
    {
        Assert.Equal(new ProcessedOutcome(VideoStatus.Rejected, VideoFailure.NotAVideo),
            VideoRules.OnProcessed(VideoStatus.Processing, new("v1", ProviderState.Failed, Failure: VideoFailure.NotAVideo), Max, MaxSeconds));
        Assert.Equal(new ProcessedOutcome(VideoStatus.Rejected, VideoFailure.ProcessingFailed),
            VideoRules.OnProcessed(VideoStatus.Processing, new("v1", ProviderState.Failed), Max, MaxSeconds));
    }

    [Fact]
    public void Processed_Ready_ButOverTheLimits_IsRejected()
    {
        Assert.Equal(new ProcessedOutcome(VideoStatus.Rejected, VideoFailure.VideoTooLarge),
            VideoRules.OnProcessed(VideoStatus.Processing, new("v1", ProviderState.Ready, 30, Max + 1), Max, MaxSeconds));
        Assert.Equal(new ProcessedOutcome(VideoStatus.Rejected, VideoFailure.VideoTooLong),
            VideoRules.OnProcessed(VideoStatus.Processing, new("v1", ProviderState.Ready, MaxSeconds + 1, 1000), Max, MaxSeconds));
    }

    // ---- Who can see and watch ----

    [Theory]
    [InlineData(VideoStatus.PendingReview, null)]
    [InlineData(VideoStatus.Published, null)]
    [InlineData(VideoStatus.Rejected, null)]
    [InlineData(VideoStatus.Removed, null)]
    [InlineData(VideoStatus.Draft, VideoError.VideoNotReady)]
    [InlineData(VideoStatus.Uploaded, VideoError.VideoNotReady)]
    [InlineData(VideoStatus.Processing, VideoError.VideoNotReady)]
    [InlineData(VideoStatus.Failed, VideoError.VideoNotFound)]
    public void Watch_TheUploader_OnceProcessed(VideoStatus status, VideoError? expected) =>
        Assert.Equal(expected, VideoRules.CanWatch(status, isMine: true, isReviewer: false, blocked: false));

    [Theory]
    [InlineData(VideoStatus.Published, false, false, null)]
    [InlineData(VideoStatus.Published, false, true, VideoError.VideoNotFound)]   // a block either way
    [InlineData(VideoStatus.PendingReview, false, false, VideoError.VideoNotFound)]
    [InlineData(VideoStatus.Rejected, false, false, VideoError.VideoNotFound)]
    [InlineData(VideoStatus.Removed, false, false, VideoError.VideoNotFound)]
    [InlineData(VideoStatus.PendingReview, true, false, null)]                   // reviewers, for review
    [InlineData(VideoStatus.Rejected, true, false, null)]
    [InlineData(VideoStatus.Removed, true, false, null)]                         // so an Admin can restore it
    [InlineData(VideoStatus.Processing, true, false, VideoError.VideoNotFound)]  // never "not ready" to others
    [InlineData(VideoStatus.Draft, true, false, VideoError.VideoNotFound)]
    [InlineData(VideoStatus.Failed, false, false, VideoError.VideoNotFound)]
    public void Watch_Others_PublishedOnly(VideoStatus status, bool reviewer, bool blocked, VideoError? expected) =>
        Assert.Equal(expected, VideoRules.CanWatch(status, isMine: false, reviewer, blocked));

    [Theory]
    [InlineData(VideoStatus.Draft)]
    [InlineData(VideoStatus.Processing)]
    [InlineData(VideoStatus.Failed)]
    [InlineData(VideoStatus.Removed)]
    public void See_TheUploader_Always(VideoStatus status) =>
        Assert.Null(VideoRules.CanSee(status, isMine: true, isReviewer: false, blocked: false));

    [Fact]
    public void See_OnlyPublished_ForEveryoneElse()
    {
        foreach (var status in Enum.GetValues<VideoStatus>())
            Assert.Equal(status == VideoStatus.Published ? null : VideoError.VideoNotFound,
                VideoRules.CanSee(status, isMine: false, isReviewer: false, blocked: false));
    }

    // ---- Reasons ----

    [Theory]
    [InlineData("unsafe", VideoRejectReason.Unsafe)]
    [InlineData("child_identifiable", VideoRejectReason.ChildIdentifiable)]
    [InlineData("Child identifiable", VideoRejectReason.ChildIdentifiable)]
    [InlineData("poor-quality", VideoRejectReason.PoorQuality)]
    [InlineData("off_topic", VideoRejectReason.OffTopic)]
    [InlineData("RIGHTS", VideoRejectReason.Rights)]
    public void Reason_FromTheList(string reason, VideoRejectReason expected)
    {
        var (code, note, error) = VideoRules.CheckReason(reason, "  ");
        Assert.Equal((expected, (string?)null, (VideoError?)null), (code, note, error));
    }

    [Theory]
    [InlineData(null, null, VideoError.ReasonRequired)]
    [InlineData(" ", null, VideoError.ReasonRequired)]
    [InlineData("rude", null, VideoError.ReasonInvalid)]
    [InlineData("0", null, VideoError.ReasonInvalid)]       // enum numbers aren't reasons
    [InlineData("other", null, VideoError.NoteRequired)]
    [InlineData("other", "   ", VideoError.NoteRequired)]
    public void Reason_Refused(string? reason, string? note, VideoError expected) =>
        Assert.Equal(expected, VideoRules.CheckReason(reason, note).Error);

    [Fact]
    public void Reason_Other_KeepsTheTrimmedNote_UpTo500()
    {
        Assert.Equal((VideoRejectReason.Other, "a note", (VideoError?)null), VideoRules.CheckReason("other", "  a note "));
        Assert.Null(VideoRules.CheckReason("other", new string('a', 500)).Error);
        Assert.Equal(VideoError.NoteTooLong, VideoRules.CheckReason("other", new string('a', 501)).Error);
    }

    // ---- Stuck uploads ----

    private static readonly DateTimeOffset Start = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(VideoStatus.Draft, 119, 120, null)]                     // link still works, under 2 h
    [InlineData(VideoStatus.Draft, 121, 120, VideoEvent.UploadExpired)]
    [InlineData(VideoStatus.Draft, 121, 180, null)]                     // over 2 h but the link still works
    [InlineData(VideoStatus.Uploaded, 121, 120, VideoEvent.TimedOut)]
    [InlineData(VideoStatus.Processing, 119, 120, null)]
    [InlineData(VideoStatus.PendingReview, 600, 120, null)]             // finished: never stuck
    [InlineData(VideoStatus.Failed, 600, 120, null)]
    public void Stuck_After2Hours(VideoStatus status, int minutesLater, int linkMinutes, VideoEvent? expected) =>
        Assert.Equal(expected, VideoRules.Stuck(status, Start, null, Start.AddMinutes(linkMinutes), Start.AddMinutes(minutesLater)));

    [Fact]
    public void Stuck_Processing_CountsFromWhenTheFileArrived()
    {
        var arrived = Start.AddMinutes(100);
        Assert.Null(VideoRules.Stuck(VideoStatus.Processing, Start, arrived, Start.AddMinutes(120), arrived.AddMinutes(119)));
        Assert.Equal(VideoEvent.TimedOut, VideoRules.Stuck(VideoStatus.Processing, Start, arrived, Start.AddMinutes(120), arrived.AddMinutes(121)));
        Assert.Equal(VideoStatus.Failed, VideoRules.Next(VideoStatus.Processing, VideoEvent.TimedOut));
        Assert.Null(VideoRules.Next(VideoStatus.PendingReview, VideoEvent.TimedOut));
    }

    // ---- Stale queue alert ----

    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Stale_OnlyPast24Hours_AndAtMostOncePer24Hours()
    {
        Assert.False(VideoRules.ShouldAlertStale(null, null, Now));                                  // empty queue
        Assert.False(VideoRules.ShouldAlertStale(Now.AddHours(-24), null, Now));                     // exactly 24 h
        Assert.True(VideoRules.ShouldAlertStale(Now.AddHours(-24).AddMinutes(-1), null, Now));
        Assert.False(VideoRules.ShouldAlertStale(Now.AddHours(-30), Now.AddHours(-23), Now));        // told recently
        Assert.True(VideoRules.ShouldAlertStale(Now.AddHours(-50), Now.AddHours(-24), Now));
    }

    // The community rule after CanSee/CanWatch (SPEC.md Sprint 5, "Who can see a video", step 3).
    [Theory]
    //          mine   reviewer visible member closed  expected
    [InlineData(true,  false,   false,  false, true,   null)]
    [InlineData(false, true,    false,  false, true,   null)]
    [InlineData(false, false,   false,  true,  false,  VideoError.VideoNotFound)]
    [InlineData(false, false,   true,   true,  false,  null)]
    [InlineData(false, false,   true,   true,  true,   null)]
    [InlineData(false, false,   true,   false, true,   VideoError.VideoNotFound)]
    [InlineData(false, false,   true,   false, false,  VideoError.NotAMember)]
    public void CanReach_LetsMembersUploadersAndReviewersIn_AndAsksOthersToJoin(bool mine, bool reviewer, bool visible, bool member, bool closed, VideoError? expected) =>
        Assert.Equal(expected, VideoRules.CanReach(mine, reviewer, visible, member, closed));
}
