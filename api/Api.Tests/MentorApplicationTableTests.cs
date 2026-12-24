using Api.Data;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

// The Sprint 7 tables (SPEC.md "Database (migration MentorApplications)"), and the sign-up change that
// replaced role_requests for Mentors.
[Collection("api")]
public class MentorApplicationTableTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    private static MentorApplication NewApplication(Guid user, MentorApplicationStatus status = MentorApplicationStatus.Submitted,
        string statement = "I've led a new-parents group for three years.") => new()
    {
        Id = Guid.NewGuid(), UserId = user, Status = status, Statement = statement, CodeOfConductVersion = 1,
        CodeOfConductAcceptedAt = DateTimeOffset.UtcNow, SubmittedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        DecidedAt = status is MentorApplicationStatus.Approved or MentorApplicationStatus.Rejected or MentorApplicationStatus.Suspended
            ? DateTimeOffset.UtcNow : null,
    };

    private Task SaveAsync(object row) => t.Db(async db => { db.Add(row); await db.SaveChangesAsync(); });

    private async Task<MentorApplication> SavedAsync()
    {
        var application = NewApplication(await t.WriterAsync());
        await SaveAsync(application);
        return application;
    }

    [Fact]
    public async Task TheHouseRules_KeepVersion1AsPublished_AndVersion2IsCurrent()
    {
        var first = await t.Db(db => db.HouseRules.SingleAsync(h => h.Version == 1));
        Assert.Equal(RulesSeed.HouseRulesV1, first.Text);
        var current = await t.Db(db => db.HouseRules.OrderByDescending(h => h.Version).FirstAsync());
        Assert.Equal((2, RulesSeed.HouseRules), (current.Version, current.Text));
        Assert.DoesNotContain(JourneySeed.Marker, current.Text);
    }

    [Fact]
    public void Version2_ChangesOnlyRule2_ToAllowDeclaredPicturesOfChildren()
    {
        string[] Lines(string text) => text.Split('\n');
        var changed = Lines(RulesSeed.HouseRulesV1).Zip(Lines(RulesSeed.HouseRules)).Where(p => p.First != p.Second).ToList();
        var (before, after) = Assert.Single(changed);
        Assert.StartsWith("2. Keep children safe and private.", before);
        Assert.Contains("photos", before);
        Assert.Contains("your own or you have their parent's permission", after);
        Assert.Contains("tick the box", after);
        Assert.Contains("moderator checks every picture", after);
        Assert.Contains("full name, school, address", after);
    }

    [Fact]
    public async Task TheCodeOfConduct_IsSeededAtVersion1()
    {
        var current = await t.Db(db => db.CodesOfConduct.OrderByDescending(c => c.Version).FirstAsync());
        Assert.Equal(1, current.Version);
        Assert.Equal(RulesSeed.MentorCodeOfConduct, current.Text);
        Assert.DoesNotContain(JourneySeed.Marker, current.Text);
    }

    [Fact]
    public async Task AnApplication_IsSaved_WithItsStatusAsText_AndNeedsAKnownCodeOfConduct()
    {
        var application = await SavedAsync();
        Assert.Equal("Submitted", await t.Db(db => db.Database.SqlQuery<string>(
            $"""SELECT status AS "Value" FROM mentor_applications WHERE id = {application.Id}""").SingleAsync()));

        var unknown = NewApplication(await t.WriterAsync());
        unknown.CodeOfConductVersion = 999;
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(unknown));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(NewApplication(Guid.NewGuid())));          // no such user
        var blank = NewApplication(await t.WriterAsync(), statement: "   ");
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(blank));
    }

    [Theory]
    [InlineData(MentorApplicationStatus.Submitted)]
    [InlineData(MentorApplicationStatus.InReview)]
    [InlineData(MentorApplicationStatus.Approved)]
    [InlineData(MentorApplicationStatus.Suspended)]
    public async Task APersonHasOneOpenApplication(MentorApplicationStatus open)
    {
        var user = await t.WriterAsync();
        await SaveAsync(NewApplication(user, open));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(NewApplication(user)));
    }

    [Fact]
    public async Task RejectedApplications_DontCountAsOpen()
    {
        var user = await t.WriterAsync();
        await SaveAsync(NewApplication(user, MentorApplicationStatus.Rejected));
        await SaveAsync(NewApplication(user, MentorApplicationStatus.Rejected));
        await SaveAsync(NewApplication(user));
    }

    [Fact]
    public async Task ADecidedApplication_NeedsADecisionTime()
    {
        var approved = NewApplication(await t.WriterAsync(), MentorApplicationStatus.Approved);
        approved.DecidedAt = null;
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(approved));
    }

    [Fact]
    public async Task AReference_NeedsANameAndAWayToReachThem_AndGoesWithTheApplication()
    {
        var application = await SavedAsync();
        MentorReference Reference(string name, string? email, string? phone) => new()
        {
            Id = Guid.NewGuid(), ApplicationId = application.Id, Name = name, Email = email, Phone = phone,
        };
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Reference("Sam Lee", null, null)));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Reference("  ", "sam@example.com", null)));
        await SaveAsync(Reference("Sam Lee", "sam@example.com", null));
        await SaveAsync(Reference("Ana Ruiz", null, "+1 555 0100"));

        await t.Db(db => db.MentorApplications.Where(a => a.Id == application.Id).ExecuteDeleteAsync());
        Assert.False(await t.Db(db => db.MentorReferences.AnyAsync(r => r.ApplicationId == application.Id)));
    }

    [Fact]
    public async Task RejectingOrSuspending_NeedsANote_OtherChangesDont()
    {
        var application = await SavedAsync();
        MentorApplicationEvent Change(MentorApplicationStatus to, string? note) => new()
        {
            Id = Guid.NewGuid(), ApplicationId = application.Id, FromStatus = MentorApplicationStatus.InReview, ToStatus = to, Note = note,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        await SaveAsync(Change(MentorApplicationStatus.InReview, null));
        await SaveAsync(Change(MentorApplicationStatus.Approved, null));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Change(MentorApplicationStatus.Rejected, null)));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Change(MentorApplicationStatus.Suspended, "  ")));
        await SaveAsync(Change(MentorApplicationStatus.Rejected, "References couldn't be reached."));
    }

    [Fact]
    public async Task AnApplicantsAccount_TakesTheirApplication_WhileAnAdminsLeavesTheHistory()
    {
        var application = await SavedAsync();
        var adminLike = await t.WriterAsync();
        await SaveAsync(new MentorApplicationEvent
        {
            Id = Guid.NewGuid(), ApplicationId = application.Id, FromStatus = MentorApplicationStatus.Submitted,
            ToStatus = MentorApplicationStatus.InReview, ChangedById = adminLike, CreatedAt = DateTimeOffset.UtcNow,
        });
        await t.Db(db => db.Users.Where(u => u.Id == adminLike).ExecuteDeleteAsync());
        Assert.Null(await t.Db(db => db.MentorApplicationEvents.Where(e => e.ApplicationId == application.Id).Select(e => e.ChangedById).SingleAsync()));

        await t.Db(db => db.Users.Where(u => u.Id == application.UserId).ExecuteDeleteAsync());
        Assert.False(await t.Db(db => db.MentorApplications.AnyAsync(a => a.Id == application.Id)));
        Assert.False(await t.Db(db => db.MentorApplicationEvents.AnyAsync(e => e.ApplicationId == application.Id)));
    }

    // ---- Sign-up no longer makes Mentor role requests ----

    [Fact]
    public async Task SigningUpAsAMentor_MakesNoRoleRequest_ASpecialistStillDoes()
    {
        var mentor = await t.IdOfAsync(await factory.CreateUserAsync(Role.Mentor));
        var specialist = await t.IdOfAsync(await factory.CreateUserAsync(Role.Specialist));
        Assert.False(await t.Db(db => db.RoleRequests.AnyAsync(r => r.UserId == mentor)));
        Assert.True(await t.Db(db => db.RoleRequests.AnyAsync(r => r.UserId == specialist && r.Status == RoleRequestStatus.Pending)));
        Assert.False(await t.Db(db => db.UserRoles.AnyAsync(r => r.UserId == mentor)));
    }

    [Fact]
    public async Task AnApplicationBeingConsidered_ShowsAsAPendingMentorRole()
    {
        var email = await factory.CreateUserAsync(Role.Mentor);
        var id = await t.IdOfAsync(email);
        var client = await factory.CookieClientAsync(email);
        async Task<List<string?>> PendingAsync() =>
            (await (await client.GetAsync("/api/v1/users/me")).JsonAsync()).GetProperty("pendingRoles").EnumerateArray().Select(r => r.GetString()).ToList();

        Assert.Empty(await PendingAsync());
        await SaveAsync(NewApplication(id, MentorApplicationStatus.InReview));
        Assert.Equal([Role.Mentor], await PendingAsync());
        await t.Db(db => db.MentorApplications.Where(a => a.UserId == id).ExecuteUpdateAsync(s => s
            .SetProperty(a => a.Status, MentorApplicationStatus.Rejected).SetProperty(a => a.DecidedAt, DateTimeOffset.UtcNow)));
        Assert.Empty(await PendingAsync());
    }

    [Fact]
    public async Task TheApplicationTables_HoldNoSecretsOrTokens()
    {
        var columns = await t.Db(db => db.Database.SqlQuery<string>($"""
            SELECT table_name || '.' || column_name AS "Value" FROM information_schema.columns
            WHERE table_schema = 'public' AND table_name IN ('mentor_applications', 'mentor_application_references', 'mentor_application_events', 'codes_of_conduct')
            """).ToListAsync());
        Assert.Contains("mentor_application_references.email", columns);
        Assert.DoesNotContain(columns, c => c.Contains("password") || c.Contains("secret") || c.Contains("token") || c.Contains("key"));
    }
}
