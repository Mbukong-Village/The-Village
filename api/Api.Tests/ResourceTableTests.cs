using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Api.Tests;

// The Sprint 11 tables (migration Resources): resources and its search index, assistant_prompts,
// assistant_conversations, assistant_messages, users.country.
[Collection("api")]
public class ResourceTableTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private Task SaveAsync(object row) => t.Db(async db => { db.Add(row); await db.SaveChangesAsync(); });

    private async Task RefusedByAsync(string constraint, object row)
    {
        var e = await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(row));
        Assert.Equal(constraint, Assert.IsType<PostgresException>(e.InnerException).ConstraintName);
    }

    // A unique word per test, since tests share one database.
    private static string Word() => "zq" + Guid.NewGuid().ToString("N")[..10];

    private static Resource NewResource(string title = "Gentle bedtime routines", string summary = "How a calm routine helps toddlers settle.",
        ResourceStatus status = ResourceStatus.Draft, string? reviewer = null, string url = "https://example.org/bedtime",
        string[]? ages = null, string[]? topics = null, Guid? reviewedBy = null) => new()
    {
        Id = Guid.NewGuid(), Title = title, Summary = summary, SourceName = "Example Health", SourceUrl = url,
        AgeRanges = ages ?? ["12-35m"], Topics = topics ?? ["sleep"], Status = status,
        ReviewerName = reviewer, ReviewedOn = reviewer is null ? null : new DateOnly(2026, 12, 1), ReviewedBy = reviewedBy,
        CreatedAt = Now, UpdatedAt = Now,
    };

    private static Resource Reviewed(string title, string summary = "A summary.", string[]? topics = null) =>
        NewResource(title, summary, ResourceStatus.Reviewed, reviewer: "A. Okafor, health visitor", topics: topics);

    // Ids of Reviewed resources matching the words, best first (as Resource Search will rank them).
    private Task<List<Guid>> SearchAsync(string words) => t.Db(db => db.Resources
        .Where(r => r.Status == ResourceStatus.Reviewed && r.Search.Matches(EF.Functions.WebSearchToTsQuery("english", words)))
        .OrderByDescending(r => r.Search.Rank(EF.Functions.WebSearchToTsQuery("english", words)))
        .Select(r => r.Id).ToListAsync());

    [Fact]
    public async Task AResource_IsSaved_WithItsStatusAsText_AndASearchColumn()
    {
        var r = NewResource();
        await SaveAsync(r);
        var row = await t.Db(db => db.Database.SqlQuery<string>(
            $"SELECT status || ' ' || (search @@ to_tsquery('english', 'routine')) AS \"Value\" FROM resources WHERE id = {r.Id}").SingleAsync());
        Assert.Equal("Draft true", row);
    }

    [Fact]
    public async Task TheDatabase_RefusesBadResources()
    {
        await RefusedByAsync("ck_resources_title", NewResource(title: "  "));
        await RefusedByAsync("ck_resources_summary", NewResource(summary: ""));
        await RefusedByAsync("ck_resources_source_url", NewResource(url: "http://example.org"));
        await RefusedByAsync("ck_resources_source_url", NewResource(url: "https://"));
        await RefusedByAsync("ck_resources_age_ranges", NewResource(ages: []));
        await RefusedByAsync("ck_resources_topics", NewResource(topics: []));
    }

    [Fact]
    public async Task Reviewed_NeedsAReviewerAndDate_AndADraftHasNeither()
    {
        await SaveAsync(Reviewed("A reviewed one"));
        await RefusedByAsync("ck_resources_review", NewResource(status: ResourceStatus.Reviewed));
        await RefusedByAsync("ck_resources_review", NewResource(status: ResourceStatus.Reviewed, reviewer: " "));
        await RefusedByAsync("ck_resources_review", NewResource(status: ResourceStatus.Draft, reviewer: "Someone"));
        // Archived may keep its old review.
        await SaveAsync(NewResource(status: ResourceStatus.Archived, reviewer: "Someone"));
        await SaveAsync(NewResource(status: ResourceStatus.Archived));
    }

    [Fact]
    public async Task TheSearchIndex_CoversReviewedResourcesOnly()
    {
        var definition = await t.Db(db => db.Database.SqlQuery<string>(
            $"SELECT indexdef AS \"Value\" FROM pg_indexes WHERE indexname = 'ix_resources_search'").SingleAsync());
        Assert.Contains("USING gin (search)", definition);
        Assert.Contains("WHERE ((status)::text = 'Reviewed'::text)", definition);

        var trigram = await t.Db(db => db.Database.SqlQuery<string>(
            $"SELECT indexdef AS \"Value\" FROM pg_indexes WHERE indexname = 'ix_resources_title_trgm'").SingleAsync());
        Assert.Contains("gin_trgm_ops", trigram);
        Assert.Contains("WHERE ((status)::text = 'Reviewed'::text)", trigram);
    }

    [Fact]
    public async Task Search_FindsWordForms_Topics_AndRanksTitleAboveSummary()
    {
        var w = Word();
        var inTitle = Reviewed($"Naps and {w}");
        var inSummary = Reviewed("Something else", $"Mentions {w} once.");
        var topic = Reviewed($"Tablets {w}", topics: ["screen-time"]);
        var draft = NewResource(title: $"Draft {w}");
        foreach (var r in new[] { inTitle, inSummary, topic, draft }) await SaveAsync(r);

        var found = await SearchAsync(w);
        Assert.Equal(3, found.Count);                       // not the Draft
        Assert.DoesNotContain(draft.Id, found);
        Assert.Equal(inSummary.Id, found[^1]);              // title matches rank above summary ones
        Assert.Contains(inTitle.Id, await SearchAsync($"napping {w}"));   // "napping" finds "Naps"
        Assert.Equal([topic.Id], await SearchAsync($"screen {w}"));       // topic codes are searchable
    }

    [Fact]
    public async Task TheSearchColumn_FollowsEdits()
    {
        var w = Word();
        var r = Reviewed("Before");
        await SaveAsync(r);
        Assert.Empty(await SearchAsync(w));
        await t.Db(db => db.Resources.Where(x => x.Id == r.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Title, $"After {w}")));
        Assert.Equal([r.Id], await SearchAsync(w));
    }

    [Fact]
    public async Task DeletingTheReviewingAdmin_KeepsTheResource()
    {
        var admin = await t.WriterAsync(Role.Parent);   // any account will do: Admin can't be registered
        var r = NewResource(status: ResourceStatus.Reviewed, reviewer: "A. Okafor", reviewedBy: admin);
        await SaveAsync(r);
        await t.Db(db => db.Users.Where(u => u.Id == admin).ExecuteDeleteAsync());
        var kept = await t.Db(db => db.Resources.SingleAsync(x => x.Id == r.Id));
        Assert.Null(kept.ReviewedBy);
        Assert.Equal("A. Okafor", kept.ReviewerName);
    }

    // ---- assistant_prompts

    private static AssistantPrompt Prompt(int version, bool active = false, string text = "Be kind and brief.") =>
        new() { Id = Guid.NewGuid(), Version = version, Text = text, IsActive = active, CreatedAt = Now };

    [Fact]
    public async Task Prompts_HaveUniqueVersions_AndOnlyOneIsActive()
    {
        // Other tests may add prompts: use versions far from theirs, and clear the active one first.
        var v = Random.Shared.Next(100_000, int.MaxValue / 2);
        await t.Db(db => db.AssistantPrompts.Where(p => p.IsActive).ExecuteUpdateAsync(s => s.SetProperty(p => p.IsActive, false)));
        await SaveAsync(Prompt(v, active: true));
        await SaveAsync(Prompt(v + 1));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Prompt(v)));
        var e = await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Prompt(v + 2, active: true)));
        Assert.Equal("ix_assistant_prompts_active", Assert.IsType<PostgresException>(e.InnerException).ConstraintName);
        await RefusedByAsync("ck_assistant_prompts_text", Prompt(v + 3, text: " "));
        await RefusedByAsync("ck_assistant_prompts_version", Prompt(0));
        await t.Db(db => db.AssistantPrompts.Where(p => p.Version >= v).ExecuteDeleteAsync());
    }

    // ---- conversations and messages

    private async Task<(Guid Parent, Guid Child)> ChildAsync()
    {
        var parent = await t.WriterAsync(Role.Parent);
        var family = new Family { Id = Guid.NewGuid(), OwnerUserId = parent, CreatedAt = Now };
        var child = new Child { Id = Guid.NewGuid(), FamilyId = family.Id, Nickname = "Kid", BirthYear = 2024, BirthMonth = 3, CreatedAt = Now };
        await t.Db(async db => { db.Add(family); db.Add(child); await db.SaveChangesAsync(); });
        return (parent, child.Id);
    }

    private async Task<AssistantConversation> ConversationAsync(Guid user, Guid? child = null)
    {
        var c = new AssistantConversation { Id = Guid.NewGuid(), UserId = user, ChildId = child, CreatedAt = Now, LastMessageAt = Now };
        await SaveAsync(c);
        return c;
    }

    private static AssistantMessage Message(Guid conversation, AssistantRole role, AssistantOutcome? outcome = null, string text = "Hello",
        string[]? topics = null, AssistantFeedback? feedback = null, string? reason = null) => new()
    {
        Id = Guid.NewGuid(), ConversationId = conversation, Role = role, Text = text, Outcome = outcome,
        SafetyTopics = topics, Feedback = feedback, FeedbackReason = reason, CreatedAt = Now,
    };

    [Fact]
    public async Task AConversation_GoesWithItsParent_AndOutlivesTheChild()
    {
        var (parent, child) = await ChildAsync();
        var c = await ConversationAsync(parent, child);
        await SaveAsync(Message(c.Id, AssistantRole.User));

        await t.Db(db => db.Children.Where(x => x.Id == child).ExecuteDeleteAsync());
        Assert.Null(await t.Db(db => db.AssistantConversations.Where(x => x.Id == c.Id).Select(x => x.ChildId).SingleAsync()));

        await t.Db(db => db.Users.Where(u => u.Id == parent).ExecuteDeleteAsync());
        Assert.False(await t.Db(db => db.AssistantConversations.AnyAsync(x => x.Id == c.Id)));
        Assert.False(await t.Db(db => db.AssistantMessages.AnyAsync(m => m.ConversationId == c.Id)));
    }

    [Fact]
    public async Task EveryAnswer_HasAnOutcome_AndAQuestionNever()
    {
        var c = await ConversationAsync(await t.WriterAsync(Role.Parent));
        await SaveAsync(Message(c.Id, AssistantRole.User));
        var answer = Message(c.Id, AssistantRole.Assistant, AssistantOutcome.Answered);
        answer.CitedResourceIds = [Guid.NewGuid()];
        await SaveAsync(answer);
        await RefusedByAsync("ck_assistant_messages_outcome", Message(c.Id, AssistantRole.Assistant));
        await RefusedByAsync("ck_assistant_messages_outcome", Message(c.Id, AssistantRole.User, AssistantOutcome.Answered));
        await RefusedByAsync("ck_assistant_messages_text", Message(c.Id, AssistantRole.User, text: ""));
        Assert.Empty(await t.Db(db => db.AssistantMessages.Where(m => m.ConversationId == c.Id && m.Role == AssistantRole.User)
            .Select(m => m.CitedResourceIds).SingleAsync()));   // defaults to an empty list
    }

    [Fact]
    public async Task SafetyTopics_GoWithSafeGuidanceOnly()
    {
        var c = await ConversationAsync(await t.WriterAsync(Role.Parent));
        await SaveAsync(Message(c.Id, AssistantRole.Assistant, AssistantOutcome.SafeGuidance, topics: ["emergency"]));
        await RefusedByAsync("ck_assistant_messages_safety_topics", Message(c.Id, AssistantRole.Assistant, AssistantOutcome.SafeGuidance));
        await RefusedByAsync("ck_assistant_messages_safety_topics", Message(c.Id, AssistantRole.Assistant, AssistantOutcome.SafeGuidance, topics: []));
        await RefusedByAsync("ck_assistant_messages_safety_topics", Message(c.Id, AssistantRole.Assistant, AssistantOutcome.Answered, topics: ["abuse"]));
    }

    [Fact]
    public async Task Feedback_IsForAnswers_AndAReasonOnlyForNotHelpful()
    {
        var c = await ConversationAsync(await t.WriterAsync(Role.Parent));
        await SaveAsync(Message(c.Id, AssistantRole.Assistant, AssistantOutcome.Answered, feedback: AssistantFeedback.NotHelpful, reason: "unclear"));
        await SaveAsync(Message(c.Id, AssistantRole.Assistant, AssistantOutcome.Answered, feedback: AssistantFeedback.Helpful));
        await RefusedByAsync("ck_assistant_messages_feedback", Message(c.Id, AssistantRole.User, feedback: AssistantFeedback.Helpful));
        await RefusedByAsync("ck_assistant_messages_feedback",
            Message(c.Id, AssistantRole.Assistant, AssistantOutcome.Answered, feedback: AssistantFeedback.Helpful, reason: "wrong"));
    }

    // ---- users.country

    [Fact]
    public async Task ACountry_IsTwoCapitalLetters_OrNone()
    {
        var user = await t.WriterAsync(Role.Parent);
        Task SetAsync(string? country) => t.Db(db => db.Users.Where(u => u.Id == user).ExecuteUpdateAsync(s => s.SetProperty(u => u.Country, country)));
        await SetAsync("GB");
        await SetAsync(null);
        foreach (var bad in new[] { "gb", "G1" })
        {
            var e = await Assert.ThrowsAsync<PostgresException>(() => SetAsync(bad));
            Assert.Equal("ck_users_country", e.ConstraintName);
        }
        await Assert.ThrowsAsync<PostgresException>(() => SetAsync("GBR"));   // too long for the column
    }
}
