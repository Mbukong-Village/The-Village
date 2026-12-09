using System.Text.Json;
using Api.Data;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

// GET /communities, /communities/{id} and /communities/suggested (SPEC.md Sprint 3, Stories 18–21).
// Tests share one database, so anything a test creates has a unique name and assertions avoid
// depending on other tests' communities.
[Collection("api")]
public class CommunityBrowseTests(ApiFactory factory)
{
    private const string Communities = "/api/v1/communities";
    private static readonly string[] Fields =
        ["id", "name", "description", "kind", "ageRanges", "memberCount", "isMember", "myStatus", "ageLabel", "createdAt"];

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> work)
    {
        using var scope = factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static async Task<Guid> UserIdAsync(HttpClient client) =>
        (await (await client.GetAsync("/api/v1/users/me")).JsonAsync()).GetProperty("id").GetGuid();

    private async Task<(HttpClient Client, Guid UserId)> ParentAsync(int? childMonthsOld = null)
    {
        var client = await factory.CookieClientAsync(await factory.CreateUserAsync());
        if (childMonthsOld is { } m) await client.AddChildIdAsync("Bean", m);
        return (client, await UserIdAsync(client));
    }

    private static async Task<JsonElement[]> ItemsAsync(HttpClient client, string query)
    {
        var res = await client.GetAsync($"{Communities}{query}");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.JsonAsync()).GetProperty("items").EnumerateArray().ToArray();
    }

    private static JsonElement Named(IEnumerable<JsonElement> items, string name) =>
        items.Single(i => i.GetProperty("name").GetString() == name);

    private static string Str(JsonElement e, string p) => e.GetProperty(p).GetString()!;

    private Task<Guid> AddTopicAsync(string name, DateTimeOffset? archivedAt = null, int sortOrder = 50) =>
        WithDbAsync(async db =>
        {
            var c = new Community
            {
                Id = Guid.NewGuid(), Name = name, Description = "Made by a test.", Kind = CommunityKind.Topic,
                SortOrder = sortOrder, IsActive = true, ArchivedAt = archivedAt, CreatedAt = DateTimeOffset.UtcNow,
            };
            db.Communities.Add(c);
            await db.SaveChangesAsync();
            return c.Id;
        });

    private Task AddMembershipAsync(Guid userId, Guid communityId, bool current = true, bool optedOut = false) =>
        WithDbAsync(async db =>
        {
            db.CommunityMemberships.Add(new CommunityMembership
            {
                Id = Guid.NewGuid(), UserId = userId, CommunityId = communityId, JoinedAt = DateTimeOffset.UtcNow,
                LeftAt = current ? null : DateTimeOffset.UtcNow, OptedOut = optedOut, Source = MembershipSource.Joined,
            });
            return await db.SaveChangesAsync();
        });

    private Task<Guid> MonthlyIdAsync(string key) =>
        WithDbAsync(db => db.Communities.Where(c => c.Key == key).Select(c => c.Id).SingleAsync());

    [Fact]
    public async Task Browse_SortsByNameWithNumbersInOrder_WithCountsAndMyStatus_AndNoMemberDetails()
    {
        var (client, userId) = await ParentAsync(childMonthsOld: 7);

        var res = await client.GetAsync($"{Communities}?pageSize=50");
        var body = await res.Content.ReadAsStringAsync();
        var page = JsonDocument.Parse(body).RootElement;
        var items = page.GetProperty("items").EnumerateArray().ToArray();

        Assert.Equal(1, page.GetProperty("page").GetInt32());
        Assert.Equal(50, page.GetProperty("pageSize").GetInt32());
        Assert.All(items, i => Assert.Equal(Fields, i.EnumerateObject().Select(p => p.Name)));
        var monthly = (await ItemsAsync(client, "?kind=monthly&pageSize=50")).Select(i => Str(i, "name")).ToList();
        Assert.Equal(["3–5 years", "6–8 years", "9–12 years", "13–17 years", "Expecting", "Month 0", "Month 1", "Month 2"], monthly.Take(8));
        Assert.True(monthly.IndexOf("Month 9") < monthly.IndexOf("Month 10"));
        var sleep = Named(await ItemsAsync(client, "?q=sleep"), "Sleep");
        Assert.False(sleep.GetProperty("isMember").GetBoolean());
        Assert.Equal("canJoin", Str(sleep, "myStatus"));
        Assert.Equal(JsonValueKind.Null, sleep.GetProperty("ageLabel").ValueKind);
        Assert.Equal(["expecting", "0-11m", "12-35m", "3-5y"], sleep.GetProperty("ageRanges").EnumerateArray().Select(e => e.GetString()));
        // Nothing about members or children: not even the caller's own id or the child's nickname.
        Assert.DoesNotContain(userId.ToString(), body);
        Assert.DoesNotContain("Bean", body);
    }

    [Fact]
    public async Task Monthly_ShowsAgeLabels_AndOnlyTheChildsMonthIsMine()
    {
        var (client, userId) = await ParentAsync(childMonthsOld: 7);

        var monthly = await ItemsAsync(client, "?kind=monthly&pageSize=50");

        Assert.All(monthly, i => Assert.Equal("monthly", Str(i, "kind")));
        Assert.Equal("member", Str(Named(monthly, "Month 7"), "myStatus"));
        Assert.True(Named(monthly, "Month 7").GetProperty("isMember").GetBoolean());
        Assert.False(Named(monthly, "Month 8").GetProperty("isMember").GetBoolean());
        Assert.Equal("7 months", Str(Named(monthly, "Month 7"), "ageLabel"));
        Assert.Equal("notEligible", Str(Named(monthly, "Month 8"), "myStatus"));
        Assert.Equal("1 year", Str(Named(monthly, "Month 12"), "ageLabel"));
        Assert.Equal("Expecting", Str(Named(monthly, "Expecting"), "ageLabel"));
        Assert.Equal("3–5 years", Str(Named(monthly, "3–5 years"), "ageLabel"));
        Assert.True(Named(monthly, "Month 7").GetProperty("memberCount").GetInt32() >= 1);

        // Opted out (left Month 7 themselves): shown as optedOut, and not added back automatically.
        var month7 = await MonthlyIdAsync("month-7");
        await WithDbAsync(db => db.CommunityMemberships.Where(m => m.UserId == userId && m.CommunityId == month7)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.OptedOut, true).SetProperty(m => m.LeftAt, DateTimeOffset.UtcNow)));
        var detail = await (await client.GetAsync($"{Communities}/{month7}")).JsonAsync();
        Assert.Equal("optedOut", Str(detail, "myStatus"));
    }

    [Fact]
    public async Task Pages_AreCountedAndSized()
    {
        var (client, _) = await ParentAsync();

        var all = await (await client.GetAsync($"{Communities}?kind=monthly&pageSize=20&page=3")).JsonAsync();
        var huge = await (await client.GetAsync($"{Communities}?kind=monthly&pageSize=500&page=0")).JsonAsync();

        Assert.Equal(41, all.GetProperty("total").GetInt32()); // Expecting, Month 0–35, four age ranges
        Assert.Single(all.GetProperty("items").EnumerateArray());
        Assert.Equal(50, huge.GetProperty("pageSize").GetInt32());
        Assert.Equal(1, huge.GetProperty("page").GetInt32());
    }

    [Fact]
    public async Task Search_MatchesNameOrDescription_IgnoringCase_AndTreatsWildcardsLiterally()
    {
        var (client, _) = await ParentAsync();

        Assert.Contains("Potty Training", (await ItemsAsync(client, "?q=potty")).Select(i => Str(i, "name")));
        Assert.Contains("Sleep", (await ItemsAsync(client, "?q=SLEEP")).Select(i => Str(i, "name")));
        Assert.Contains("Feeding and Nutrition", (await ItemsAsync(client, "?q=fussy")).Select(i => Str(i, "name")));
        Assert.Empty(await ItemsAsync(client, "?q=%25%25"));
        Assert.Empty(await ItemsAsync(client, "?q=__"));
        Assert.Empty(await ItemsAsync(client, "?q=no-such-community"));
    }

    [Theory]
    [InlineData("?q=a", "q")]
    [InlineData("?kind=family", "kind")]
    [InlineData("?ageRange=teen", "ageRange")]
    public async Task Browse_RejectsBadFilters(string query, string field)
    {
        var (client, _) = await ParentAsync();

        var res = await client.GetAsync($"{Communities}{query}");

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.True((await res.JsonAsync()).GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task AgeRangeFilter_UsesTopicTags_AndMonthlyMonths()
    {
        var (client, _) = await ParentAsync();

        var toddler = (await ItemsAsync(client, "?ageRange=12-35m&pageSize=50")).Select(i => Str(i, "name")).ToList();
        var expecting = (await ItemsAsync(client, "?ageRange=expecting&kind=monthly")).Select(i => Str(i, "name"));

        Assert.Contains("Potty Training", toddler);
        Assert.DoesNotContain("Starting School", toddler);
        Assert.Contains("Month 12", toddler);
        Assert.Contains("Month 35", toddler);
        Assert.DoesNotContain("Month 11", toddler);
        Assert.DoesNotContain("3–5 years", toddler);
        Assert.Equal(["Expecting"], expecting);
    }

    [Fact]
    public async Task Detail_CountsCurrentMembersOnly_AndShowsEachViewerTheirOwnStatus()
    {
        var name = $"Test topic {Guid.NewGuid():N}";
        var id = await AddTopicAsync(name);
        var (a, aId) = await ParentAsync();
        var (_, bId) = await ParentAsync();
        var (_, cId) = await ParentAsync();
        var (d, _) = await ParentAsync();
        await AddMembershipAsync(aId, id);
        await AddMembershipAsync(bId, id);
        await AddMembershipAsync(cId, id, current: false);

        var forA = await (await a.GetAsync($"{Communities}/{id}")).JsonAsync();
        var forD = await (await d.GetAsync($"{Communities}/{id}")).JsonAsync();

        Assert.Equal(2, forA.GetProperty("memberCount").GetInt32());
        Assert.Equal("member", Str(forA, "myStatus"));
        Assert.Equal("canJoin", Str(forD, "myStatus"));
        Assert.Equal(name, Str(forD, "name"));
    }

    [Fact]
    public async Task Detail_IsNotFound_ForUnknownAndUnusedMonthlyCommunities()
    {
        var (client, _) = await ParentAsync();
        var unused = await WithDbAsync(async db =>
        {
            var c = new Community
            {
                Id = Guid.NewGuid(), Key = $"test-{Guid.NewGuid():N}", Name = "Unused", Kind = CommunityKind.Monthly,
                IsActive = false, CreatedAt = DateTimeOffset.UtcNow,
            };
            db.Communities.Add(c);
            await db.SaveChangesAsync();
            return c.Id;
        });

        foreach (var id in new[] { Guid.NewGuid(), unused })
        {
            var res = await client.GetAsync($"{Communities}/{id}");
            Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
            Assert.Equal("community_not_found", Str(await res.JsonAsync(), "title"));
        }
    }

    [Fact]
    public async Task Archived_IsNotFound_NotListed_AndNeverSuggested()
    {
        var prefix = $"Arch {Guid.NewGuid():N}";
        var archived = await AddTopicAsync($"{prefix} old", archivedAt: DateTimeOffset.UtcNow);
        await AddTopicAsync($"{prefix} live");
        await WithDbAsync(db =>
        {
            // Tagged for the parent's child, so only the archive keeps it out of the suggestions.
            db.CommunityAgeRanges.Add(new CommunityAgeRange { CommunityId = archived, AgeRangeCode = "0-11m" });
            return db.SaveChangesAsync();
        });
        var (client, _) = await ParentAsync(childMonthsOld: 7);

        var found = await ItemsAsync(client, $"?q={Uri.EscapeDataString(prefix)}");
        var detail = await client.GetAsync($"{Communities}/{archived}");
        var suggested = await ItemsAsync(client, "/suggested");

        Assert.Equal([$"{prefix} live"], found.Select(i => Str(i, "name")));
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
        Assert.Equal("community_not_found", Str(await detail.JsonAsync(), "title"));
        Assert.DoesNotContain(suggested, i => i.GetProperty("id").GetGuid() == archived);
    }

    [Fact]
    public async Task Suggested_IsTopicsTaggedWithMyChildsAgeRange_ThatIHaveNotJoined()
    {
        var (client, userId) = await ParentAsync(childMonthsOld: 7);   // 0–11 months
        var sleep = await WithDbAsync(db => db.Communities.Where(c => c.Name == "Sleep").Select(c => c.Id).SingleAsync());
        await AddMembershipAsync(userId, sleep);

        var items = await ItemsAsync(client, "/suggested");

        Assert.All(items, i => Assert.Equal("topic", Str(i, "kind")));
        Assert.All(items, i => Assert.Contains("0-11m", i.GetProperty("ageRanges").EnumerateArray().Select(e => e.GetString())));
        Assert.True(items.Length <= 6);
        // Tagged 0–11m: Sleep (joined, so left out), Feeding, Working Parents, Health, Self-care.
        Assert.Equal(
            ["Feeding and Nutrition", "Health and Wellbeing", "Parent Self-care", "Working Parents"],
            items.Select(t => Str(t, "name")).Order());
    }

    [Fact]
    public async Task Suggested_FollowsEachChildsAgeRange_AndIsEmptyWithoutChildren()
    {
        var (toddler, _) = await ParentAsync(childMonthsOld: 20);   // 12–35 months
        var (noKids, _) = await ParentAsync();

        var names = (await ItemsAsync(toddler, "/suggested")).Select(i => Str(i, "name")).ToList();

        Assert.Contains("Potty Training", names);
        Assert.Contains("Screen Time", names);
        Assert.DoesNotContain("Starting School", names);
        Assert.Empty(await ItemsAsync(noKids, "/suggested"));
    }

    [Fact]
    public async Task Mine_ListsMonthlyFirst_ThenTopicsByName_OnlyCurrentOnes()
    {
        var (client, userId) = await ParentAsync(childMonthsOld: 7);
        var (b, z) = (await AddTopicAsync($"Zz {Guid.NewGuid():N}"), await AddTopicAsync($"Bb {Guid.NewGuid():N}"));
        var gone = await AddTopicAsync($"Aa {Guid.NewGuid():N}");
        await AddMembershipAsync(userId, b);
        await AddMembershipAsync(userId, z);
        await AddMembershipAsync(userId, gone, current: false);

        var mine = await ItemsAsync(client, "/mine");

        Assert.Equal(["monthly", "topic", "topic"], mine.Select(i => Str(i, "kind")));
        Assert.Equal("Month 7", Str(mine[0], "name"));
        Assert.StartsWith("Bb ", Str(mine[1], "name"));
        Assert.StartsWith("Zz ", Str(mine[2], "name"));
        Assert.All(mine, i => Assert.True(i.GetProperty("isMember").GetBoolean()));
    }

    [Fact]
    public async Task NoEndpoint_ReturnsMembers()
    {
        var topic = await AddTopicAsync($"Private {Guid.NewGuid():N}");
        var others = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            var email = await factory.CreateUserAsync();
            var c = await factory.CookieClientAsync(email);
            await AddMembershipAsync(await UserIdAsync(c), topic);
            others.Add(email);
        }
        var (client, userId) = await ParentAsync(childMonthsOld: 7);
        await AddMembershipAsync(userId, topic);
        var otherIds = await WithDbAsync(db => db.Users.Where(u => others.Contains(u.Email!)).Select(u => u.Id.ToString()).ToListAsync());

        var bodies = new List<string>();
        foreach (var path in new[] { "?pageSize=50", $"?q=Private", "/mine", "/suggested", $"/{topic}" })
            bodies.Add(await (await client.GetAsync($"{Communities}{path}")).Content.ReadAsStringAsync());
        bodies.Add(await (await client.PostAsync($"{Communities}/{topic}/leave", null)).Content.ReadAsStringAsync());
        bodies.Add(await (await client.PostAsync($"{Communities}/{topic}/join", null)).Content.ReadAsStringAsync());

        foreach (var body in bodies)
        {
            foreach (var secret in others.Concat(otherIds).Append(userId.ToString()).Append("Bean"))
                Assert.DoesNotContain(secret, body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\"members\"", body);
            Assert.DoesNotContain("userId", body, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Contains("\"memberCount\":3", bodies[4]);
    }

    [Fact]
    public async Task ApprovedMentors_SeeTopicCommunitiesOnly()
    {
        var mentor = await factory.CookieClientAsync(await factory.ApprovedAsync("Mentor"));
        var month7 = await MonthlyIdAsync("month-7");

        var all = await (await mentor.GetAsync($"{Communities}?pageSize=50")).JsonAsync();
        var monthly = await (await mentor.GetAsync($"{Communities}?kind=monthly")).JsonAsync();

        Assert.All(all.GetProperty("items").EnumerateArray(), i => Assert.Equal("topic", Str(i, "kind")));
        Assert.Equal(0, monthly.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await mentor.GetAsync($"{Communities}/{month7}")).StatusCode);
        Assert.Equal("canJoin", Str(Named(await ItemsAsync(mentor, "?q=sleep"), "Sleep"), "myStatus"));
        Assert.Empty(await ItemsAsync(mentor, "/suggested"));
    }

    [Fact]
    public async Task MentorsAwaitingApproval_AreRefused()
    {
        var pending = await factory.CookieClientAsync(await factory.CreateUserAsync("Mentor"));

        Assert.Equal(HttpStatusCode.Forbidden, (await pending.GetAsync(Communities)).StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/mine")]
    [InlineData("/suggested")]
    [InlineData("/7e57c0de-0000-4000-8000-000000000001")]
    public async Task SignedOutVisitors_AreRefused(string path)
    {
        var res = await factory.CreateApiClient().GetAsync($"{Communities}{path}");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }
}
