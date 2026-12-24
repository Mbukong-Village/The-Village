using Api.Data.Entities;
using Api.Posting;

namespace Api.Tests;

// Pure unit tests of the posting rules: no database.
public class PostingRulesTests
{
    private static readonly Guid Me = Guid.NewGuid(), Other = Guid.NewGuid();

    private static WriterFacts Allowed => new(IsMember: true, CommunityReadOnly: false, IsSuspended: false,
        EmailVerified: true, AcceptedCurrentHouseRules: true);

    // ---- Reading ----

    [Fact]
    public void Read_NeedsAVisibleCommunity() =>
        Assert.Equal(PostingError.CommunityNotFound, PostingRules.CanRead(communityVisible: false, isMember: true, communityReadOnly: false));

    [Fact]
    public void Read_NeedsMembership() =>
        Assert.Equal(PostingError.NotAMember, PostingRules.CanRead(true, isMember: false, communityReadOnly: false));

    [Fact]
    public void Read_ArchivedCommunity_IsOpenToMembers_AndNotFoundToOthers()
    {
        Assert.Null(PostingRules.CanRead(true, isMember: true, communityReadOnly: true));
        Assert.Equal(PostingError.CommunityNotFound, PostingRules.CanRead(true, isMember: false, communityReadOnly: true));
    }

    // ---- Writing ----

    [Fact]
    public void Write_AllowedWhenEveryConditionHolds() => Assert.Null(PostingRules.CanWrite(Allowed));

    [Fact]
    public void Write_NeedsMembership() =>
        Assert.Equal(PostingError.NotAMember, PostingRules.CanWrite(Allowed with { IsMember = false }));

    [Fact]
    public void Write_ArchivedCommunity_IsReadOnly() =>
        Assert.Equal(PostingError.CommunityArchived, PostingRules.CanWrite(Allowed with { CommunityReadOnly = true }));

    [Fact]
    public void Write_RefusesSuspendedAccounts() =>
        Assert.Equal(PostingError.AccountSuspended, PostingRules.CanWrite(Allowed with { IsSuspended = true }));

    [Fact]
    public void Write_RefusesUnverifiedEmails() =>
        Assert.Equal(PostingError.EmailUnverified, PostingRules.CanWrite(Allowed with { EmailVerified = false }));

    [Fact]
    public void Write_NeedsTheCurrentHouseRules() =>
        Assert.Equal(PostingError.HouseRulesNotAccepted, PostingRules.CanWrite(Allowed with { AcceptedCurrentHouseRules = false }));

    [Fact]
    public void Write_GivesTheFirstReasonInOrder()
    {
        var nothing = new WriterFacts(false, true, true, false, false);
        Assert.Equal(PostingError.NotAMember, PostingRules.CanWrite(nothing));
        Assert.Equal(PostingError.CommunityArchived, PostingRules.CanWrite(nothing with { IsMember = true }));
        Assert.Equal(PostingError.AccountSuspended, PostingRules.CanWrite(nothing with { IsMember = true, CommunityReadOnly = false }));
        Assert.Equal(PostingError.EmailUnverified,
            PostingRules.CanWrite(nothing with { IsMember = true, CommunityReadOnly = false, IsSuspended = false }));
    }

    // ---- Seeing content ----

    [Fact]
    public void See_PublishedContent() =>
        Assert.True(PostingRules.CanSee(Me, Other, ContentStatus.Published, deleted: false, authorHidden: false));

    [Fact]
    public void See_PendingContent_OnlyIfMine()
    {
        Assert.True(PostingRules.CanSee(Me, Me, ContentStatus.Pending, false, false));
        Assert.False(PostingRules.CanSee(Me, Other, ContentStatus.Pending, false, false));
    }

    [Fact]
    public void See_NeverDeletedContent_EvenMine() =>
        Assert.False(PostingRules.CanSee(Me, Me, ContentStatus.Published, deleted: true, authorHidden: false));

    [Fact]
    public void See_NeverContentFromABlockedOrBlockingAuthor() =>
        Assert.False(PostingRules.CanSee(Me, Other, ContentStatus.Published, deleted: false, authorHidden: true));

    // ---- Comments, authorship ----

    [Fact]
    public void Comment_LockedPost_IsRefused() =>
        Assert.Equal(PostingError.PostLocked, PostingRules.CanComment(locked: true, ContentStatus.Published));

    [Fact]
    public void Comment_PendingPost_IsRefused() =>
        Assert.Equal(PostingError.PostAwaitingReview, PostingRules.CanComment(locked: false, ContentStatus.Pending));

    [Fact]
    public void Comment_OpenPublishedPost_IsAllowed() => Assert.Null(PostingRules.CanComment(false, ContentStatus.Published));

    [Fact]
    public void Like_PendingPost_IsRefused_LockedIsNot()
    {
        Assert.Equal(PostingError.PostAwaitingReview, PostingRules.CanLike(ContentStatus.Pending));
        Assert.Null(PostingRules.CanLike(ContentStatus.Published));
    }

    [Fact]
    public void Change_OnlyTheAuthor()
    {
        Assert.Null(PostingRules.CanChange(Me, Me));
        Assert.Equal(PostingError.NotAuthor, PostingRules.CanChange(Me, Other));
    }

    // ---- Screening ----

    private static ScreeningResult Result(ScreeningVerdict v, params PersonalDetail[] details) => new(v, details);

    [Fact]
    public void Screen_Passed_Publishes() =>
        Assert.Equal(ScreenAction.Publish, PostingRules.Decide(Result(ScreeningVerdict.Passed), confirmed: false).Action);

    [Fact]
    public void Screen_Flagged_IsHeldForReview() =>
        Assert.Equal(ScreenAction.HoldForReview, PostingRules.Decide(Result(ScreeningVerdict.Flagged), false).Action);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Screen_Blocked_IsRefused_EvenIfConfirmed(bool confirmed) =>
        Assert.Equal(ScreenAction.Refuse,
            PostingRules.Decide(Result(ScreeningVerdict.Blocked, PersonalDetail.PhoneNumber), confirmed).Action);

    [Fact]
    public void Screen_PersonalDetails_AskToConfirm_WithTheKindsFound()
    {
        var d = PostingRules.Decide(Result(ScreeningVerdict.Passed, PersonalDetail.PhoneNumber, PersonalDetail.StreetAddress), false);

        Assert.Equal(ScreenAction.AskToConfirm, d.Action);
        Assert.Equal([PersonalDetail.PhoneNumber, PersonalDetail.StreetAddress], d.Details);
    }

    [Fact]
    public void Screen_PersonalDetails_Confirmed_Publishes() =>
        Assert.Equal(ScreenAction.Publish,
            PostingRules.Decide(Result(ScreeningVerdict.Passed, PersonalDetail.EmailAddress), confirmed: true).Action);

    [Fact]
    public void Screen_PersonalDetailsConfirmed_ButFlagged_IsStillHeld() =>
        Assert.Equal(ScreenAction.HoldForReview,
            PostingRules.Decide(Result(ScreeningVerdict.Flagged, PersonalDetail.EmailAddress), confirmed: true).Action);

    [Fact]
    public void Status_NewItems_PublishedOrPending()
    {
        Assert.Equal(ContentStatus.Published, PostingRules.StatusFor(ScreenAction.Publish));
        Assert.Equal(ContentStatus.Pending, PostingRules.StatusFor(ScreenAction.HoldForReview));
    }

    [Fact]
    public void Status_Edit_FlaggedGoesPending_PassingKeepsTheStatus()
    {
        Assert.Equal(ContentStatus.Pending, PostingRules.StatusFor(ScreenAction.HoldForReview, ContentStatus.Published));
        Assert.Equal(ContentStatus.Published, PostingRules.StatusFor(ScreenAction.Publish, ContentStatus.Published));
        // Editing can't take an item out of review.
        Assert.Equal(ContentStatus.Pending, PostingRules.StatusFor(ScreenAction.Publish, ContentStatus.Pending));
    }

    // ---- Plain text ----

    [Fact]
    public void Clean_Trims() => Assert.Equal("Hello there", PostingRules.Clean("  \n Hello there \t\n", 2000).Text);

    [Fact]
    public void Clean_KeepsInnerLineBreaks_AsNewlines() =>
        Assert.Equal("one\ntwo\nthree", PostingRules.Clean("one\r\ntwo\rthree", 2000).Text);

    [Theory]
    [InlineData("<b>Hi</b> there", "Hi there")]
    [InlineData("<script>alert(1)</script>", "alert(1)")]
    [InlineData("<a href=\"https://x.test\">link</a>", "link")]
    [InlineData("before<!-- hidden -->after", "beforeafter")]
    [InlineData("<IMG SRC=x onerror=alert(1)>ok", "ok")]
    public void Clean_RemovesHtml(string raw, string expected) => Assert.Equal(expected, PostingRules.Clean(raw, 2000).Text);

    [Theory]
    [InlineData("3 < 5 and 7 > 2")]
    [InlineData("love you <3")]
    [InlineData("Visit https://example.org/a?b=1&c=2 for more")]
    [InlineData("&lt;b&gt; stays as typed")]
    public void Clean_KeepsTextThatOnlyLooksLikeMarkup(string raw) => Assert.Equal(raw, PostingRules.Clean(raw, 2000).Text);

    [Fact]
    public void Clean_DropsControlCharacters_ButKeepsTabs() =>
        Assert.Equal("a\tbc", PostingRules.Clean("a\tb\u0000\u0007c", 2000).Text);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n\t ")]
    [InlineData("<p></p> <br/>")]
    public void Clean_Empty_IsRefused(string? raw)
    {
        var r = PostingRules.Clean(raw, 2000);
        Assert.Null(r.Text);
        Assert.Equal(PostingError.BodyEmpty, r.Error);
    }

    [Theory]
    [InlineData(Post.MaxBodyLength)]
    [InlineData(PostComment.MaxBodyLength)]
    public void Clean_Length_UpToTheLimit(int max)
    {
        Assert.Null(PostingRules.Clean(new string('a', max), max).Error);
        Assert.Equal(PostingError.BodyTooLong, PostingRules.Clean(new string('a', max + 1), max).Error);
        Assert.Null(PostingRules.Clean("a", max).Error); // 1 is the minimum
    }

    [Fact]
    public void Clean_Length_CountsCharactersLikePostgres()
    {
        // 1,000 emoji are 2,000 UTF-16 units but 1,000 characters.
        var emoji = string.Concat(Enumerable.Repeat("😀", PostComment.MaxBodyLength));
        Assert.Null(PostingRules.Clean(emoji, PostComment.MaxBodyLength).Error);
        Assert.Equal(PostingError.BodyTooLong, PostingRules.Clean(emoji + "😀", PostComment.MaxBodyLength).Error);
    }

    [Fact]
    public void Clean_Length_IsMeasuredAfterTrimming() =>
        Assert.Null(PostingRules.Clean("  " + new string('a', 1000) + "  ", 1000).Error);

    [Fact]
    public void Codes_AreTheErrorNames_InOneStyle()
    {
        Assert.Equal("NotAMember", PostingRules.Code(PostingError.NotAMember));
        Assert.Equal("PostNotFound", PostingRules.Code(PostingError.PostNotFound));
        var codes = Enum.GetValues<PostingError>().Select(PostingRules.Code).ToList();
        Assert.Equal(codes.Count, codes.Distinct().Count());
        Assert.Equal("PersonalDetailsWarning", PostingRules.Code(PostingError.PersonalDetailsWarning));
    }

    // ---- Review before publishing ----

    [Fact]
    public void ReviewAll_HoldsEveryNewPost_AndEveryEdit_EvenOfAnApprovedOne()
    {
        Assert.Equal(ContentStatus.Pending, PostingRules.StatusFor(ScreenAction.Publish, reviewAll: true));
        Assert.Equal(ContentStatus.Pending, PostingRules.StatusFor(ScreenAction.Publish, ContentStatus.Published, reviewAll: true));
        Assert.Equal(ContentStatus.Pending, PostingRules.StatusFor(ScreenAction.HoldForReview, reviewAll: true));
    }

    [Fact]
    public void EditingARejectedItem_SendsItBackForReview_WithOrWithoutReviewAll()
    {
        Assert.Equal(ContentStatus.Pending, PostingRules.StatusFor(ScreenAction.Publish, ContentStatus.Rejected));
        Assert.Equal(ContentStatus.Pending, PostingRules.StatusFor(ScreenAction.Publish, ContentStatus.Rejected, reviewAll: true));
    }

    [Fact]
    public void RejectedPosts_TakeNoCommentsOrLikes()
    {
        Assert.Equal(PostingError.PostRejected, PostingRules.CanComment(locked: false, ContentStatus.Rejected));
        Assert.Equal(PostingError.PostRejected, PostingRules.CanLike(ContentStatus.Rejected));
    }

    private static readonly DateTimeOffset Seen = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    private static PostingError? Review(bool moderator = true, Guid? author = null, ContentStatus status = ContentStatus.Pending,
        bool deleted = false, DateTimeOffset? submitted = null, DateTimeOffset? seen = null) =>
        PostingRules.CanReview(moderator, Me, author ?? Other, status, deleted, submitted ?? Seen, seen ?? Seen);

    [Fact]
    public void Review_IsForModerators_OnPendingPostsOfOthers_AtTheVersionSeen()
    {
        Assert.Null(Review());
        Assert.Equal(PostingError.NotModerator, Review(moderator: false));
        Assert.Equal(PostingError.PostNotFound, Review(deleted: true));
        Assert.Equal(PostingError.CannotReviewOwn, Review(author: Me));
        Assert.Equal(PostingError.NotAwaitingReview, Review(status: ContentStatus.Published));
        Assert.Equal(PostingError.NotAwaitingReview, Review(status: ContentStatus.Rejected));
        Assert.Equal(PostingError.ChangedDuringReview, Review(submitted: Seen.AddSeconds(5)));
    }

    [Fact]
    public void RejectionReason_IsOptionalPlainText_UpTo500Characters()
    {
        Assert.Equal(new CleanedText(null, null), PostingRules.CleanReason("   "));
        Assert.Equal("Off topic", PostingRules.CleanReason("  <b>Off topic</b> ").Text);
        Assert.Equal(PostingError.ReasonTooLong, PostingRules.CleanReason(new string('a', 501)).Error);
        Assert.Equal(500, PostingRules.CleanReason(new string('a', 500)).Text!.Length);
    }
}
