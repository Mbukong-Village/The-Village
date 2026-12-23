using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

// The Sprint 6 tables (SPEC.md "Database (migration Sessions)"): what the database itself refuses.
[Collection("api")]
public class SessionTableTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    private async Task<(Guid Host, Guid Community)> HostAsync()
    {
        var host = await t.WriterAsync(Role.Mentor);
        var community = await t.TopicAsync();
        await t.JoinAsync(host, community);
        return (host, community);
    }

    private static LiveSession NewSession(Guid host, Guid community, int capacity = 10, int minutes = 60, string title = "Sleep Q&A") => new()
    {
        Id = Guid.NewGuid(), HostId = host, CommunityId = community, Title = title, StartsAt = DateTimeOffset.UtcNow.AddDays(1),
        DurationMinutes = minutes, Capacity = capacity, Status = LiveSessionStatus.Scheduled,
        CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
    };

    private async Task<LiveSession> SavedSessionAsync()
    {
        var (host, community) = await HostAsync();
        var session = NewSession(host, community);
        await t.Db(async db => { db.LiveSessions.Add(session); await db.SaveChangesAsync(); });
        return session;
    }

    private Task SaveAsync(object entity) => t.Db(async db => { db.Add(entity); await db.SaveChangesAsync(); });

    [Fact]
    public async Task ASession_IsSaved_WithItsStatusAsText()
    {
        var session = await SavedSessionAsync();
        Assert.Equal("Scheduled", await t.Db(db => db.Database.SqlQuery<string>($"""SELECT status AS "Value" FROM sessions WHERE id = {session.Id}""").SingleAsync()));
    }

    [Theory]
    [InlineData(1, 60, "Sleep Q&A")]     // capacity under 2
    [InlineData(101, 60, "Sleep Q&A")]   // over 100
    [InlineData(10, 14, "Sleep Q&A")]    // under 15 minutes
    [InlineData(10, 181, "Sleep Q&A")]   // over 180
    [InlineData(10, 60, "   ")]          // blank title
    public async Task OutOfRangeSessions_AreRefusedByTheDatabase(int capacity, int minutes, string title)
    {
        var (host, community) = await HostAsync();
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(NewSession(host, community, capacity, minutes, title)));
    }

    [Fact]
    public async Task Cancelled_AndCancelledAt_GoTogether()
    {
        var (host, community) = await HostAsync();
        var cancelledWithoutTime = NewSession(host, community);
        cancelledWithoutTime.Status = LiveSessionStatus.Cancelled;
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(cancelledWithoutTime));
        var timeWithoutCancelled = NewSession(host, community);
        timeWithoutCancelled.CancelledAt = DateTimeOffset.UtcNow;
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(timeWithoutCancelled));
    }

    [Fact]
    public async Task ARegistration_IsOnePerPersonPerSession_AndRegisteredNeedsATime()
    {
        var session = await SavedSessionAsync();
        var user = await t.WriterAsync();
        SessionRegistration Row(RegistrationStatus status, DateTimeOffset? at) => new()
        {
            SessionId = session.Id, UserId = user, Status = status, RequestedAt = DateTimeOffset.UtcNow, RegisteredAt = at, UpdatedAt = DateTimeOffset.UtcNow,
        };
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Row(RegistrationStatus.Registered, null)));
        await SaveAsync(Row(RegistrationStatus.Waitlisted, null));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Row(RegistrationStatus.Registered, DateTimeOffset.UtcNow)));
        Assert.Equal("Waitlisted", await t.Db(db => db.Database.SqlQuery<string>(
            $"""SELECT status AS "Value" FROM session_registrations WHERE session_id = {session.Id}""").SingleAsync()));
    }

    [Fact]
    public async Task AReminder_IsRecordedOncePerPersonKindAndStartTime()
    {
        var session = await SavedSessionAsync();
        var user = await t.WriterAsync();
        SessionReminderSent Sent(DateTimeOffset startsAt) => new()
        {
            SessionId = session.Id, UserId = user, Kind = SessionReminderKind.Before24Hours, StartsAt = startsAt, SentAt = DateTimeOffset.UtcNow,
        };
        await SaveAsync(Sent(session.StartsAt));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Sent(session.StartsAt)));
        await SaveAsync(Sent(session.StartsAt.AddHours(2)));   // moved: reminded again
    }

    [Fact]
    public async Task ABlankChatMessage_IsRefused_AndChatGoesWithTheSession()
    {
        var session = await SavedSessionAsync();
        SessionChatMessage Message(string text) => new()
        {
            Id = Guid.NewGuid(), SessionId = session.Id, AuthorId = session.HostId, Text = text, CreatedAt = DateTimeOffset.UtcNow,
        };
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Message("  ")));
        await SaveAsync(Message("Welcome, everyone"));
        await SaveAsync(new SessionRegistration
        {
            SessionId = session.Id, UserId = await t.WriterAsync(), Status = RegistrationStatus.Waitlisted, RequestedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        });

        await t.Db(db => db.LiveSessions.Where(s => s.Id == session.Id).ExecuteDeleteAsync());
        Assert.False(await t.Db(db => db.SessionChatMessages.AnyAsync(m => m.SessionId == session.Id)));
        Assert.False(await t.Db(db => db.SessionRegistrations.AnyAsync(r => r.SessionId == session.Id)));
    }

    [Fact]
    public async Task ACommunityWithSessions_CantBeDeleted()
    {
        var session = await SavedSessionAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => t.Db(db => db.Communities.Where(c => c.Id == session.CommunityId).ExecuteDeleteAsync()));
    }

    [Fact]
    public async Task Notifications_CanPointAtASession_AndOnlyThoseMarkedEmailWaitForTheDispatcher()
    {
        var session = await SavedSessionAsync();
        var user = await t.WriterAsync();
        var emailed = new Notification { Id = Guid.NewGuid(), UserId = user, Kind = NotificationKind.SessionPlaceOpened, SessionId = session.Id, Email = true, CreatedAt = DateTimeOffset.UtcNow };
        var inAppOnly = new Notification { Id = Guid.NewGuid(), UserId = user, Kind = NotificationKind.VideoApproved, CreatedAt = DateTimeOffset.UtcNow };
        await SaveAsync(emailed);
        await SaveAsync(inAppOnly);
        var queue = await t.Db(db => db.Notifications.Where(n => n.Email && n.EmailedAt == null && n.UserId == user).Select(n => n.Id).ToListAsync());
        Assert.Equal([emailed.Id], queue);
        Assert.Equal("SessionPlaceOpened", await t.Db(db => db.Database.SqlQuery<string>($"""SELECT kind AS "Value" FROM notifications WHERE id = {emailed.Id}""").SingleAsync()));

        // The notice outlives the session row; it just no longer points at it.
        await t.Db(db => db.LiveSessions.Where(s => s.Id == session.Id).ExecuteDeleteAsync());
        Assert.Null(await t.Db(db => db.Notifications.Where(n => n.Id == emailed.Id).Select(n => n.SessionId).SingleAsync()));
    }

    [Fact]
    public async Task TheSessionTables_HoldNoSecretsTokensOrConnectionStrings()
    {
        var columns = await t.Db(db => db.Database.SqlQuery<string>($"""
            SELECT table_name || '.' || column_name AS "Value" FROM information_schema.columns
            WHERE table_schema = 'public' AND table_name IN ('sessions', 'session_registrations', 'session_chat_messages', 'session_reminders_sent')
            """).ToListAsync());
        Assert.Contains("sessions.acs_room_id", columns);
        Assert.Contains("session_registrations.acs_user_id", columns);
        Assert.DoesNotContain(columns, c => c.Contains("key") || c.Contains("secret") || c.Contains("token") || c.Contains("connection")
            || c.Contains("url") || c.Contains("recording"));
    }

    [Fact]
    public async Task TheIndexes_ServeTheWaitlistAndTheReminderJob()
    {
        var indexes = await t.Db(db => db.Database.SqlQuery<string>($"""
            SELECT indexdef AS "Value" FROM pg_indexes WHERE tablename IN ('sessions', 'session_registrations', 'notifications')
            """).ToListAsync());
        Assert.Contains(indexes, i => i.Contains("ix_session_registrations_queue") && i.Contains("(session_id, status, requested_at)"));
        Assert.Contains(indexes, i => i.Contains("ix_sessions_scheduled_start") && i.Contains("'Scheduled'"));
        Assert.Contains(indexes, i => i.Contains("ix_notifications_to_email") && i.Contains("emailed_at IS NULL"));
    }
}
