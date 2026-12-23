using Api.Audit;
using Api.Calls;
using Api.Data;
using Api.Data.Entities;
using Api.Notifications;
using Api.Posting;
using Microsoft.EntityFrameworkCore;

namespace Api.Sessions;

public record SessionInput(
    Guid CommunityId, string? Title, string? Description, DateTimeOffset StartsAt, int DurationMinutes, int Capacity, bool Confirmed = false);

// A change: only the fields given change.
public record SessionChange(
    string? Title, string? Description, DateTimeOffset? StartsAt, int? DurationMinutes, int? Capacity, bool Confirmed = false);

// What anyone who can see the session gets. No room id, no attendee names. MyStatus is
// registered / waitlisted / removed / null; WaitlistPosition is set only while waitlisted.
public record SessionView(
    Guid Id, Guid CommunityId, string CommunityName, Guid HostId, string HostDisplayName, bool IsHost,
    string Title, string? Description, DateTimeOffset StartsAt, int DurationMinutes, DateTimeOffset EndsAt,
    int Capacity, int PlacesLeft, int WaitlistLength, string Status, bool Locked,
    string? MyStatus, int? WaitlistPosition, DateTimeOffset? CancelledAt);

public record SessionResult<T>(T? Value, SessionError? Error = null, IReadOnlyList<PersonalDetail>? Details = null)
{
    public bool Ok => Error is null;
    public static implicit operator SessionResult<T>(SessionError e) => new(default, e);
}

/*
 * Sessions (SPEC.md Sprint 6): creating, listing, reading, changing and cancelling. Only Mentors and
 * Creators host; each session gets one invite-only call room from ICallProvider, made before the row is
 * saved (if the call service fails, nothing is saved). Changes and cancelling lock the session row
 * (SELECT … FOR UPDATE) so they can't cross with registrations. Titles and descriptions never go into
 * logs, audit entries or error messages.
 */
public class SessionService(
    AppDbContext db, PostService posts, IContentScreeningService screen, ICallProvider calls, AuditLog audit, NotificationService notifications,
    TimeProvider time, ILogger<SessionService> log)
{
    public const int PageSize = 20;

    // ---- Creating ----

    public async Task<SessionResult<SessionView>> CreateAsync(Guid userId, SessionInput input, CancellationToken ct = default)
    {
        if (!SessionRules.CanHost(await RolesAsync(userId, ct))) return SessionError.NotAHost;
        var reader = await posts.ReaderAsync(userId, ct);
        if (PostingRules.CanWrite(PostService.Facts(reader, true, false)) is { } writeError) return Map(writeError);
        if (!await db.Communities.AnyAsync(c => c.Id == input.CommunityId && c.ArchivedAt == null, ct)) return SessionError.CommunityNotFound;
        if (!reader.Memberships.Contains(input.CommunityId)) return SessionError.NotAMember;

        var now = Now();
        if ((SessionRules.CheckStart(input.StartsAt, now) ?? SessionRules.CheckDuration(input.DurationMinutes)
            ?? SessionRules.CheckCapacity(input.Capacity)) is { } e) return e;
        var text = await PrepareTextAsync(input.Title, input.Description, input.Confirmed, ct);
        if (text.Error is not null) return new SessionResult<SessionView>(default, text.Error, text.Details);

        var startsAt = input.StartsAt.ToUniversalTime();
        var (from, until) = SessionRules.RoomTimes(startsAt, input.DurationMinutes);
        string roomId;
        try { roomId = await calls.CreateRoomAsync(from, until, ct); }
        catch (CallProviderUnavailableException) { return SessionError.CallServiceUnavailable; }

        var session = new LiveSession
        {
            Id = Guid.NewGuid(), CommunityId = input.CommunityId, HostId = userId, Title = text.Title!, Description = text.Description,
            FlaggedByScreening = text.Flagged, StartsAt = startsAt, DurationMinutes = input.DurationMinutes, Capacity = input.Capacity,
            Status = LiveSessionStatus.Scheduled, AcsRoomId = roomId, CreatedAt = now, UpdatedAt = now,
        };
        db.LiveSessions.Add(session);
        audit.Record(userId, AuditActions.SessionCreated, "session", session.Id, new { session.CommunityId, flagged = text.Flagged });
        try { await db.SaveChangesAsync(ct); }
        catch
        {
            await DeleteRoomQuietlyAsync(roomId);
            throw;
        }
        return await ViewAsync(userId, session.Id, ct);
    }

    // ---- Reading ----

    // Members of the session's community (and the host, and Moderators) can see it. Unknown, or across
    // a block: SessionNotFound. Not a member: NotAMember, and nothing about the session.
    public async Task<SessionResult<SessionView>> GetAsync(Guid userId, Guid sessionId, CancellationToken ct = default)
    {
        var reader = await posts.ReaderAsync(userId, ct);
        var s = await db.LiveSessions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == sessionId, ct);
        if (CanSee(reader, s) is { } e) return e;
        return await ViewAsync(userId, sessionId, ct);
    }

    // A community's sessions that haven't ended, soonest first. Cancelled ones are left out, except for
    // people who were registered or waitlisted, who see them as cancelled.
    public async Task<SessionResult<ItemsPage<SessionView>>> CommunityAsync(Guid userId, Guid communityId, string? cursor, CancellationToken ct = default)
    {
        var reader = await posts.ReaderAsync(userId, ct);
        if (!await db.Communities.AnyAsync(c => c.Id == communityId && c.ArchivedAt == null, ct)) return SessionError.CommunityNotFound;
        if (!reader.Memberships.Contains(communityId) && !reader.IsModerator) return SessionError.NotAMember;

        var now = time.GetUtcNow();
        var hidden = reader.HiddenAuthors.ToList();
        var mine = db.SessionRegistrations.Where(r => r.UserId == userId
            && (r.Status == RegistrationStatus.Registered || r.Status == RegistrationStatus.Waitlisted)).Select(r => r.SessionId);
        var query = db.LiveSessions.AsNoTracking().Where(s => s.CommunityId == communityId && !hidden.Contains(s.HostId)
            && s.StartsAt.AddMinutes(s.DurationMinutes) > now
            && (s.Status == LiveSessionStatus.Scheduled || mine.Contains(s.Id) || s.HostId == userId));
        if (PostService.Cursor.Decode(cursor) is { } c)
            query = query.Where(s => EF.Functions.GreaterThan(ValueTuple.Create(s.StartsAt, s.Id), ValueTuple.Create(c.At, c.Id)));
        var rows = await query.OrderBy(s => s.StartsAt).ThenBy(s => s.Id).Select(s => new { s.Id, s.StartsAt }).Take(PageSize + 1).ToListAsync(ct);
        var page = rows.Take(PageSize).ToList();
        var next = rows.Count > PageSize ? PostService.Cursor.Encode(page[^1].StartsAt, page[^1].Id) : null;
        return new SessionResult<ItemsPage<SessionView>>(new ItemsPage<SessionView>(await ViewsAsync(userId, page.Select(p => p.Id).ToList(), ct), next));
    }

    // ---- Changing ----

    public async Task<SessionResult<SessionView>> ChangeAsync(Guid userId, Guid sessionId, SessionChange change, CancellationToken ct = default)
    {
        if (change is { Title: null, Description: null, StartsAt: null, DurationMinutes: null, Capacity: null }) return SessionError.NothingToChange;
        var reader = await posts.ReaderAsync(userId, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LockAsync(sessionId, ct);
        if (CanSee(reader, s) is { } seeError) return seeError;
        if (s!.HostId != userId) return SessionError.NotHost;
        var now = Now();
        if (SessionRules.CanChange(SessionRules.Phase(s.Status, s.StartsAt, s.DurationMinutes, now)) is { } phaseError) return phaseError;
        if (PostingRules.CanWrite(PostService.Facts(reader, true, false)) is { } writeError) return Map(writeError);

        var startsAt = change.StartsAt?.ToUniversalTime() ?? s.StartsAt;
        var duration = change.DurationMinutes ?? s.DurationMinutes;
        if (change.StartsAt is not null && SessionRules.CheckStart(startsAt, now) is { } startError) return startError;
        if (SessionRules.CheckDuration(duration) is { } durationError) return durationError;
        if (change.Capacity is { } capacity)
        {
            if (SessionRules.CheckCapacity(capacity) is { } capacityError) return capacityError;
            var registered = await db.SessionRegistrations.CountAsync(r => r.SessionId == sessionId && r.Status == RegistrationStatus.Registered, ct);
            if (capacity < registered) return SessionError.CapacityBelowRegistered;
        }
        bool? flagged = null;
        if (change.Title is not null || change.Description is not null)
        {
            var text = await PrepareTextAsync(change.Title ?? s.Title, change.Description ?? s.Description, change.Confirmed, ct);
            if (text.Error is not null) return new SessionResult<SessionView>(default, text.Error, text.Details);
            s.Title = text.Title!;
            s.Description = text.Description;
            s.FlaggedByScreening = text.Flagged;
            flagged = text.Flagged;
        }

        var moved = startsAt != s.StartsAt || duration != s.DurationMinutes;
        if (moved && s.AcsRoomId is not null)
        {
            var (from, until) = SessionRules.RoomTimes(startsAt, duration);
            try { await calls.UpdateRoomAsync(s.AcsRoomId, from, until, ct); }
            catch (CallProviderUnavailableException) { return SessionError.CallServiceUnavailable; }
        }
        s.StartsAt = startsAt;
        s.DurationMinutes = duration;
        if (change.Capacity is { } c) s.Capacity = c;
        s.UpdatedAt = now;
        audit.Record(userId, AuditActions.SessionChanged, "session", s.Id, new { moved, capacity = change.Capacity, flagged });
        await db.SaveChangesAsync(ct);
        // More places: the waitlist moves up at once.
        if (change.Capacity is not null) await PromoteAsync(s, now, ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(userId, sessionId, ct);
    }

    // ---- Registering and leaving ----

    // Takes a place, or joins the waitlist when it's full. Registering twice changes nothing. Runs with
    // the session row locked, so two people asking for the last place get one place between them.
    public async Task<SessionResult<SessionView>> RegisterAsync(Guid userId, Guid sessionId, CancellationToken ct = default)
    {
        var reader = await posts.ReaderAsync(userId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LockAsync(sessionId, ct);
        if (CanSee(reader, s) is { } seeError) return seeError;
        if (s!.HostId == userId) return SessionError.CannotRegisterOwn;
        var now = Now();
        if (SessionRules.CanRegister(SessionRules.Phase(s.Status, s.StartsAt, s.DurationMinutes, now)) is { } phaseError) return phaseError;

        var mine = await db.SessionRegistrations.SingleOrDefaultAsync(r => r.SessionId == sessionId && r.UserId == userId, ct);
        if (mine?.Status == RegistrationStatus.Removed) return SessionError.RemovedFromSession;
        if (mine?.Status is RegistrationStatus.Registered or RegistrationStatus.Waitlisted) return await ViewAsync(userId, sessionId, ct);
        if (PostingRules.CanWrite(PostService.Facts(reader, true, false)) is { } writeError) return Map(writeError);

        var registered = await CountAsync(sessionId, RegistrationStatus.Registered, ct);
        var waitlisted = await CountAsync(sessionId, RegistrationStatus.Waitlisted, ct);
        var status = SessionRules.PlaceFor(registered, s.Capacity, waitlisted);
        if (mine is null)
        {
            mine = new SessionRegistration { SessionId = sessionId, UserId = userId };
            db.SessionRegistrations.Add(mine);
        }
        // Coming back after leaving: back of the queue, as a new request.
        mine.Status = status;
        mine.RequestedAt = now;
        mine.RegisteredAt = status == RegistrationStatus.Registered ? now : null;
        mine.Muted = false;
        mine.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(userId, sessionId, ct);
    }

    // Leaves (a place or the waitlist) until the session ends. A freed place goes to the first person
    // waiting, in the same transaction. Leaving when not registered changes nothing. Works across a
    // block, so nobody is stuck registered for a session they can no longer see.
    public async Task<SessionError?> LeaveAsync(Guid userId, Guid sessionId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LockAsync(sessionId, ct);
        if (s is null) return SessionError.SessionNotFound;
        var now = Now();
        var phase = SessionRules.Phase(s.Status, s.StartsAt, s.DurationMinutes, now);
        if (phase == SessionPhase.Ended) return SessionError.SessionEnded;

        var mine = await db.SessionRegistrations.SingleOrDefaultAsync(r => r.SessionId == sessionId && r.UserId == userId, ct);
        if (mine?.Status is not (RegistrationStatus.Registered or RegistrationStatus.Waitlisted)) return null;
        var hadPlace = mine.Status == RegistrationStatus.Registered;
        mine.Status = RegistrationStatus.Left;
        mine.RegisteredAt = null;
        mine.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        if (hadPlace) await PromoteAsync(s, now, ct);
        await tx.CommitAsync(ct);
        return null;
    }

    // Fills free places from the waitlist, first come first served, and tells each person promoted.
    // Call only inside a transaction that holds the session row's lock (LockAsync): that is what makes
    // two promotions at once pick different people and never go over capacity.
    private async Task PromoteAsync(LiveSession s, DateTimeOffset now, CancellationToken ct)
    {
        var registered = await CountAsync(s.Id, RegistrationStatus.Registered, ct);
        var waitlisted = await CountAsync(s.Id, RegistrationStatus.Waitlisted, ct);
        var count = SessionRules.ToPromote(SessionRules.Phase(s.Status, s.StartsAt, s.DurationMinutes, now), registered, s.Capacity, waitlisted);
        if (count == 0) return;
        var next = await db.SessionRegistrations.Where(r => r.SessionId == s.Id && r.Status == RegistrationStatus.Waitlisted)
            .OrderBy(r => r.RequestedAt).ThenBy(r => r.UserId).Take(count).ToListAsync(ct);
        foreach (var r in next)
        {
            r.Status = RegistrationStatus.Registered;
            r.RegisteredAt = now;
            r.UpdatedAt = now;
            notifications.AddForSession(r.UserId, NotificationKind.SessionPlaceOpened, s.Id);
        }
        await db.SaveChangesAsync(ct);
    }

    private Task<int> CountAsync(Guid sessionId, RegistrationStatus status, CancellationToken ct) =>
        db.SessionRegistrations.CountAsync(r => r.SessionId == sessionId && r.Status == status, ct);

    // ---- Cancelling ----

    // The host, or a Moderator/Admin, before it ends. The room is deleted afterwards; if the call service
    // is down then, the room stays until its end time and nobody new is added to it.
    public async Task<SessionResult<SessionView>> CancelAsync(Guid userId, Guid sessionId, CancellationToken ct = default)
    {
        var reader = await posts.ReaderAsync(userId, ct);
        string? roomId;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var s = await LockAsync(sessionId, ct);
            if (CanSee(reader, s) is { } seeError) return seeError;
            if (s!.HostId != userId && !reader.IsModerator) return SessionError.NotHost;
            var now = Now();
            if (SessionRules.CanCancel(SessionRules.Phase(s.Status, s.StartsAt, s.DurationMinutes, now)) is { } e) return e;
            s.Status = LiveSessionStatus.Cancelled;
            s.CancelledAt = now;
            s.CancelledById = userId;
            s.UpdatedAt = now;
            roomId = s.AcsRoomId;
            audit.Record(userId, AuditActions.SessionCancelled, "session", s.Id, new { byHost = s.HostId == userId });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        if (roomId is not null) await DeleteRoomQuietlyAsync(roomId);
        return await ViewAsync(userId, sessionId, ct);
    }

    // ---- Helpers ----

    private static SessionError? CanSee(PostService.Reader reader, LiveSession? s) =>
        s is null || reader.HiddenAuthors.Contains(s.HostId) ? SessionError.SessionNotFound
        : s.HostId == reader.UserId || reader.IsModerator || reader.Memberships.Contains(s.CommunityId) ? null
        : SessionError.NotAMember;

    private async Task<LiveSession?> LockAsync(Guid sessionId, CancellationToken ct) =>
        await db.LiveSessions.FromSql($"SELECT * FROM sessions WHERE id = {sessionId} FOR UPDATE").SingleOrDefaultAsync(ct);

    private record PreparedText(string? Title, string? Description, bool Flagged, SessionError? Error = null, IReadOnlyList<PersonalDetail>? Details = null);

    private async Task<PreparedText> PrepareTextAsync(string? rawTitle, string? rawDescription, bool confirmed, CancellationToken ct)
    {
        var title = PostingRules.Clean(rawTitle, LiveSession.MaxTitleLength);
        if (title.Error is { } t) return new PreparedText(null, null, false, t == PostingError.BodyEmpty ? SessionError.TitleEmpty : SessionError.TitleTooLong);
        string? description = null;
        if (!string.IsNullOrWhiteSpace(rawDescription))
        {
            var d = PostingRules.Clean(rawDescription, LiveSession.MaxDescriptionLength);
            if (d.Error is not null) return new PreparedText(null, null, false, SessionError.DescriptionTooLong);
            description = d.Text;
        }
        var decision = PostingRules.Decide(await screen.ScreenAsync(description is null ? title.Text! : $"{title.Text}\n\n{description}", ct), confirmed);
        return decision.Action switch
        {
            ScreenAction.Refuse => new PreparedText(null, null, false, SessionError.ContentBlocked),
            ScreenAction.AskToConfirm => new PreparedText(null, null, false, SessionError.PersonalDetailsWarning, decision.Details),
            _ => new PreparedText(title.Text, description, decision.Action == ScreenAction.HoldForReview),
        };
    }

    private async Task DeleteRoomQuietlyAsync(string roomId)
    {
        try { await calls.DeleteRoomAsync(roomId, CancellationToken.None); }
        catch (CallProviderUnavailableException) { log.LogWarning("A session's call room couldn't be deleted; it closes at its end time."); }
    }

    private async Task<SessionResult<SessionView>> ViewAsync(Guid userId, Guid sessionId, CancellationToken ct) =>
        new((await ViewsAsync(userId, [sessionId], ct)).Single());

    private async Task<List<SessionView>> ViewsAsync(Guid userId, IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var now = time.GetUtcNow();
        var rows = await db.LiveSessions.AsNoTracking().Where(s => ids.Contains(s.Id))
            .Select(s => new
            {
                Session = s,
                Community = db.Communities.Where(c => c.Id == s.CommunityId).Select(c => c.Name).Single(),
                Host = db.Profiles.Where(p => p.UserId == s.HostId).Select(p => p.DisplayName).SingleOrDefault(),
                Registered = db.SessionRegistrations.Count(r => r.SessionId == s.Id && r.Status == RegistrationStatus.Registered),
                Waitlisted = db.SessionRegistrations.Count(r => r.SessionId == s.Id && r.Status == RegistrationStatus.Waitlisted),
                Mine = db.SessionRegistrations.Where(r => r.SessionId == s.Id && r.UserId == userId).Select(r => new { r.Status, r.RequestedAt, r.UserId }).SingleOrDefault(),
            }).ToListAsync(ct);

        // Waitlist positions for the reader's own waitlisted rows: how many asked before them, plus one.
        var waitlisted = rows.Where(r => r.Mine?.Status == RegistrationStatus.Waitlisted).ToList();
        var positions = new Dictionary<Guid, int>();
        foreach (var w in waitlisted)
            positions[w.Session.Id] = 1 + await db.SessionRegistrations.CountAsync(r => r.SessionId == w.Session.Id && r.Status == RegistrationStatus.Waitlisted
                && (r.RequestedAt < w.Mine!.RequestedAt || (r.RequestedAt == w.Mine.RequestedAt && r.UserId.CompareTo(userId) < 0)), ct);

        var byId = rows.ToDictionary(r => r.Session.Id);
        return ids.Where(byId.ContainsKey).Select(id =>
        {
            var r = byId[id];
            var s = r.Session;
            var my = r.Mine?.Status switch
            {
                RegistrationStatus.Registered => "registered",
                RegistrationStatus.Waitlisted => "waitlisted",
                RegistrationStatus.Removed => "removed",
                _ => null,
            };
            return new SessionView(s.Id, s.CommunityId, r.Community, s.HostId, r.Host ?? "", s.HostId == userId,
                s.Title, s.Description, s.StartsAt, s.DurationMinutes, s.EndsAt,
                s.Capacity, Math.Max(0, s.Capacity - r.Registered), r.Waitlisted,
                SessionRules.Phase(s.Status, s.StartsAt, s.DurationMinutes, now).ToString().ToLowerInvariant(), s.LockedAt is not null,
                my, positions.TryGetValue(id, out var p) ? p : null, s.CancelledAt);
        }).ToList();
    }

    private async Task<HashSet<string>> RolesAsync(Guid userId, CancellationToken ct) =>
        (await db.UserRoles.Where(ur => ur.UserId == userId).Join(db.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name!).ToListAsync(ct)).ToHashSet();

    private static SessionError Map(PostingError e) => e switch
    {
        PostingError.AccountSuspended => SessionError.AccountSuspended,
        PostingError.EmailUnverified => SessionError.EmailUnverified,
        _ => SessionError.HouseRulesNotAccepted,
    };

    // Postgres keeps microseconds: drop the last tick digit so saved and returned times match.
    private DateTimeOffset Now()
    {
        var now = time.GetUtcNow();
        return now.AddTicks(-(now.Ticks % 10));
    }
}
