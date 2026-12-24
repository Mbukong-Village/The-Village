using System.Net;
using System.Net.Http.Json;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

// GET /users/me/export (SPEC.md "Account deletion and data export"): the person's own data as JSON,
// never other people's names or text, reviewer notes or identities; not cached; once an hour.
[Collection("api")]
public class AccountExportTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    [Fact]
    public async Task HasMyOwnData_AndNothingOfOtherPeoples()
    {
        var community = await t.TopicAsync();
        var (me, email) = await t.WriterAccountAsync(displayName: "Exporting Ellie");
        var other = await t.WriterAsync(displayName: "Private Pat");
        await t.JoinAsync(me, community);
        await t.JoinAsync(other, community);
        var client = await factory.CookieClientAsync(email);
        Assert.Equal(HttpStatusCode.Created, (await client.AddChildAsync("Pip", 7)).StatusCode);
        var mine = await t.PostAsync(me, community, "My own words about naps");
        var theirs = await t.PostAsync(other, community, "Pat's words, not mine");
        await t.CommentAsync(me, theirs.Id, "My reply to Pat");
        await t.CommentAsync(other, mine.Id, "Pat's reply to me");
        await t.Db(async db =>
        {
            db.PostLikes.Add(new PostLike { PostId = theirs.Id, UserId = me, CreatedAt = DateTimeOffset.UtcNow });
            db.ContentReports.Add(new ContentReport
            {
                Id = Guid.NewGuid(), TargetType = ReportTarget.Post, TargetId = theirs.Id, ReporterId = me, Reason = "spam",
                Note = "My own report note", Status = ReportStatus.Open, CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        });

        var res = await client.GetAsync("/api/v1/users/me/export");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("no-store", res.Headers.CacheControl?.ToString());
        Assert.Equal("attachment", res.Content.Headers.ContentDisposition?.DispositionType);
        var text = await res.Content.ReadAsStringAsync();
        foreach (var own in new[] { email, "Exporting Ellie", "Pip", "My own words about naps", "My reply to Pat", "My own report note" })
            Assert.Contains(own, text);
        foreach (var notMine in new[] { "Private Pat", "Pat's words", "Pat's reply" })
            Assert.DoesNotContain(notMine, text);

        var data = (await res.JsonAsync()).GetProperty("data");
        Assert.Equal(theirs.Id, data.GetProperty("likes").GetProperty("posts")[0].GetProperty("postId").GetGuid());
        Assert.Contains(data.GetProperty("communities").EnumerateArray(), c => c.GetProperty("community").GetString() != null);
    }

    [Fact]
    public async Task VideoReviews_ShowTheDecision_NotTheReviewerOrTheirNote()
    {
        var community = await t.TopicAsync();
        var (me, email) = await t.WriterAccountAsync(Role.Mentor);
        await t.JoinAsync(me, community);
        var admin = await t.IdOfAsync(await factory.AdminEmailAsync());
        await t.Db(async db =>
        {
            var now = DateTimeOffset.UtcNow;
            var video = new Video
            {
                Id = Guid.NewGuid(), UploaderId = me, CommunityId = community, Title = "My bath video", Status = VideoStatus.Rejected,
                ContentType = "video/mp4", DeclaredSizeBytes = 1000, ProviderVideoId = Guid.NewGuid().ToString(), CreatedAt = now, UploadExpiresAt = now.AddHours(2),
            };
            db.Videos.Add(video);
            db.VideoReviews.Add(new VideoReview
            {
                Id = Guid.NewGuid(), VideoId = video.Id, ReviewerId = admin, Decision = VideoReviewDecision.Rejected,
                Reason = VideoRejectReason.Privacy, Note = "Reviewer-only note", CreatedAt = now,
            });
            await db.SaveChangesAsync();
        });

        var text = await (await (await factory.CookieClientAsync(email)).GetAsync("/api/v1/users/me/export")).Content.ReadAsStringAsync();

        Assert.Contains("My bath video", text);
        Assert.Contains("Privacy", text);
        Assert.DoesNotContain("Reviewer-only note", text);
        Assert.DoesNotContain(admin.ToString(), text);
    }

    [Fact]
    public async Task OnceAnHour_AndOnlyWhenSignedIn()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateApiClient().GetAsync("/api/v1/users/me/export")).StatusCode);

        await using var limited = factory.WithWebHostBuilder(b => b.UseSetting("RateLimits:ExportsPerHour", "1"));
        var (_, email) = await t.WriterAccountAsync();
        var client = limited.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        (await client.LoginAsync(email, cookies: true)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/users/me/export")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/api/v1/users/me/export")).StatusCode);
    }
}
