using System.Net.Http.Json;
using System.Text.Json;
using Api.Tests.Infrastructure;
using static Api.Tests.Infrastructure.TestFamily;

namespace Api.Tests;

[Collection("api")]
public class FamilyChildrenTests(ApiFactory factory)
{
    private async Task<HttpClient> ParentAsync() =>
        await factory.CookieClientAsync(await factory.CreateUserAsync("Parent"));

    [Fact]
    public async Task Add_TrimsNicknameAndReturnsCalculatedAge()
    {
        var parent = await ParentAsync();

        var res = await parent.AddChildAsync("  Bean  ", monthsOld: 15);

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var child = await res.JsonAsync();
        Assert.Equal($"/api/v1/family/children/{child.GetProperty("id").GetString()}", res.Headers.Location?.ToString());
        Assert.Equal("Bean", child.GetProperty("nickname").GetString());
        Assert.Equal(15, child.GetProperty("ageInMonths").GetInt32());
        Assert.Equal("1 year 3 months", child.GetProperty("ageLabel").GetString());
        Assert.Equal("12-35m", child.GetProperty("ageRange").GetProperty("key").GetString());
        Assert.Equal(3, child.GetProperty("journeyStage").GetProperty("id").GetInt32());
        Assert.False(child.GetProperty("isExpecting").GetBoolean());
    }

    [Fact]
    public async Task Add_FutureDueMonthIsExpecting()
    {
        var parent = await ParentAsync();

        var child = await (await parent.AddChildAsync("Baby", monthsOld: -3)).JsonAsync();

        Assert.True(child.GetProperty("isExpecting").GetBoolean());
        Assert.Equal(JsonValueKind.Null, child.GetProperty("ageInMonths").ValueKind);
        Assert.Equal("expecting", child.GetProperty("ageRange").GetProperty("key").GetString());
    }

    [Fact]
    public async Task ListViewEditDelete_RoundTrip()
    {
        var parent = await ParentAsync();
        var older = await parent.AddChildIdAsync("Older", monthsOld: 80);
        var younger = await parent.AddChildIdAsync("Younger", monthsOld: 2);
        var due = await parent.AddChildIdAsync("Due", monthsOld: -2);

        // Oldest first, expected babies last.
        var list = await (await parent.GetAsync(Children)).JsonAsync();
        Assert.Equal([older, younger, due], list.EnumerateArray().Select(c => c.GetProperty("id").GetString()));

        var view = await parent.GetAsync($"{Children}/{younger}");
        Assert.Equal(HttpStatusCode.OK, view.StatusCode);
        Assert.Equal("2 months", (await view.JsonAsync()).GetProperty("ageLabel").GetString());

        var (y, m) = MonthsAgo(40);
        var edit = await parent.PutAsJsonAsync($"{Children}/{younger}", new { nickname = " Renamed ", birthYear = y, birthMonth = m });
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        var edited = await edit.JsonAsync();
        Assert.Equal("Renamed", edited.GetProperty("nickname").GetString());
        Assert.Equal("3-5y", edited.GetProperty("ageRange").GetProperty("key").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await parent.DeleteAsync($"{Children}/{younger}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await parent.GetAsync($"{Children}/{younger}")).StatusCode);
        Assert.Equal(2, (await (await parent.GetAsync(Children)).JsonAsync()).GetArrayLength());
    }

    [Fact]
    public async Task List_WithNoFamilyYet_IsEmpty()
    {
        var parent = await ParentAsync();

        var res = await parent.GetAsync(Children);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(0, (await res.JsonAsync()).GetArrayLength());
    }

    public static TheoryData<string?, int, string> InvalidChildren => new()
    {
        // nickname, months old, field with the error
        { null, 5, "nickname" },
        { "", 5, "nickname" },
        { "   ", 5, "nickname" },
        { new string('a', 51), 5, "nickname" },
        { "Teen", 216, "birthYear" },     // 18th birthday month
        { "Baby", -10, "birthYear" },     // due more than 9 months ahead
    };

    [Theory]
    [MemberData(nameof(InvalidChildren))]
    public async Task Add_RejectsInvalidInput(string? nickname, int monthsOld, string field)
    {
        var parent = await ParentAsync();
        var (birthYear, birthMonth) = MonthsAgo(monthsOld);

        var res = await parent.PostAsJsonAsync(Children, new { nickname, birthYear, birthMonth });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.True((await res.JsonAsync()).GetProperty("errors").TryGetProperty(field, out _));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public async Task Add_RejectsInvalidMonth(int birthMonth)
    {
        var parent = await ParentAsync();

        var res = await parent.PostAsJsonAsync(Children, new { nickname = "Kid", birthYear = 2024, birthMonth });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.True((await res.JsonAsync()).GetProperty("errors").TryGetProperty("birthMonth", out _));
    }

    [Fact]
    public async Task Add_AcceptsBoundaryValues()
    {
        var parent = await ParentAsync();

        Assert.Equal(HttpStatusCode.Created, (await parent.AddChildAsync(new string('a', 50), 215)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await parent.AddChildAsync("A", -9)).StatusCode);
    }

    [Fact]
    public async Task Add_EleventhChildIsRejected()
    {
        var parent = await ParentAsync();
        for (var i = 0; i < 10; i++) await parent.AddChildIdAsync($"Kid {i}", monthsOld: i);

        var res = await parent.AddChildAsync("One too many", monthsOld: 20);

        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("child_limit_reached", (await res.JsonAsync()).GetProperty("title").GetString());
        Assert.Equal(10, (await (await parent.GetAsync(Children)).JsonAsync()).GetArrayLength());
    }

    [Fact]
    public async Task ParentA_CannotReadEditOrDeleteParentBsChild()
    {
        var parentA = await ParentAsync();
        var parentB = await ParentAsync();
        await parentA.AddChildIdAsync("A's own", monthsOld: 4);
        var bChild = await parentB.AddChildIdAsync("B's child", monthsOld: 30);
        var (y, m) = MonthsAgo(5);

        var read = await parentA.GetAsync($"{Children}/{bChild}");
        var edit = await parentA.PutAsJsonAsync($"{Children}/{bChild}", new { nickname = "Hijacked", birthYear = y, birthMonth = m });
        var delete = await parentA.DeleteAsync($"{Children}/{bChild}");
        var aList = await (await parentA.GetAsync(Children)).JsonAsync();

        // 404 (not 403), so A can't even tell the child exists.
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, edit.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
        Assert.DoesNotContain(bChild, aList.EnumerateArray().Select(c => c.GetProperty("id").GetString()));

        // B's child is untouched.
        var stillThere = await parentB.GetAsync($"{Children}/{bChild}");
        Assert.Equal(HttpStatusCode.OK, stillThere.StatusCode);
        var body = await stillThere.JsonAsync();
        Assert.Equal("B's child", body.GetProperty("nickname").GetString());
        Assert.Equal(30, body.GetProperty("ageInMonths").GetInt32());
    }

    [Fact]
    public async Task UnknownChild_Is404()
    {
        var parent = await ParentAsync();

        var res = await parent.GetAsync($"{Children}/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task SignedOut_Is401_AndNonParent_Is403()
    {
        var anonymous = factory.CreateApiClient();
        var mentor = await factory.CookieClientAsync(await factory.CreateUserAsync("Mentor"));

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Children)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.AddChildAsync("Kid", 3)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mentor.GetAsync(Children)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mentor.AddChildAsync("Kid", 3)).StatusCode);
    }

    [Fact]
    public async Task Nicknames_NeverAppearInLogsOrErrors()
    {
        var parent = await ParentAsync();
        var other = await ParentAsync();
        var secret = $"Secret{Guid.NewGuid():N}";
        var id = await parent.AddChildIdAsync(secret, monthsOld: 6);
        var (y, m) = MonthsAgo(6);
        var (oldY, oldM) = MonthsAgo(300);

        // Success and failure paths that carry the nickname.
        var errors = new List<HttpResponseMessage>
        {
            await parent.PostAsJsonAsync(Children, new { nickname = secret, birthYear = oldY, birthMonth = oldM }),
            await parent.PostAsJsonAsync(Children, new { nickname = secret + new string('x', 50), birthYear = y, birthMonth = m }),
            await parent.PutAsJsonAsync($"{Children}/{id}", new { nickname = secret, birthYear = y, birthMonth = 13 }),
            await other.PutAsJsonAsync($"{Children}/{id}", new { nickname = secret, birthYear = y, birthMonth = m }),
        };
        await parent.PutAsJsonAsync($"{Children}/{id}", new { nickname = secret, birthYear = y, birthMonth = m });
        await parent.GetAsync(Dashboard);
        await parent.DeleteAsync($"{Children}/{id}");

        foreach (var res in errors)
        {
            Assert.False(res.IsSuccessStatusCode);
            Assert.DoesNotContain(secret, await res.Content.ReadAsStringAsync());
        }
        // The capture is live (EF logs every SQL command), and none of it carries the nickname.
        Assert.Contains(factory.Logs.Lines, line => line.Contains("Executed DbCommand"));
        Assert.DoesNotContain(factory.Logs.Lines, line => line.Contains(secret));
    }
}
