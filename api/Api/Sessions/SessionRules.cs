using Api.Data.Entities;

namespace Api.Sessions;

public enum SessionError
{
    NotAHost, NotHost, NotAMember, SessionNotFound, CommunityNotFound,
    TitleEmpty, TitleTooLong, DescriptionTooLong, StartTooSoon, StartTooFar, DurationInvalid, CapacityInvalid,
    CapacityBelowRegistered, SessionCancelled, SessionStarted, SessionEnded, NothingToChange,
    ContentBlocked, PersonalDetailsWarning, AccountSuspended, EmailUnverified, HouseRulesNotAccepted,
    CallServiceUnavailable, CannotRegisterOwn, RemovedFromSession,
}

// What a session looks like from outside: Ended is worked out from the times, never stored.
public enum SessionPhase { Scheduled, Live, Ended, Cancelled }

// The pure rules for sessions (SPEC.md Sprint 6, "Hosts and sessions"). No database, no clock of its own.
public static class SessionRules
{
    public static readonly TimeSpan MinLeadTime = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan MaxLeadTime = TimeSpan.FromDays(90);
    // The join window opens this long before the start; the call room opens with it.
    public static readonly TimeSpan JoinOpensBefore = TimeSpan.FromMinutes(15);

    public static bool CanHost(IReadOnlySet<string> roles) => roles.Contains(Role.Mentor) || roles.Contains(Role.Creator);

    public static SessionError? CheckStart(DateTimeOffset startsAt, DateTimeOffset now) =>
        startsAt < now + MinLeadTime ? SessionError.StartTooSoon
        : startsAt > now + MaxLeadTime ? SessionError.StartTooFar
        : null;

    public static SessionError? CheckDuration(int minutes) =>
        minutes is < LiveSession.MinDurationMinutes or > LiveSession.MaxDurationMinutes ? SessionError.DurationInvalid : null;

    public static SessionError? CheckCapacity(int capacity) =>
        capacity is < LiveSession.MinCapacity or > LiveSession.MaxCapacity ? SessionError.CapacityInvalid : null;

    public static SessionPhase Phase(LiveSessionStatus status, DateTimeOffset startsAt, int durationMinutes, DateTimeOffset now) =>
        status == LiveSessionStatus.Cancelled ? SessionPhase.Cancelled
        : now >= startsAt.AddMinutes(durationMinutes) ? SessionPhase.Ended
        : now >= startsAt ? SessionPhase.Live
        : SessionPhase.Scheduled;

    // Changes are allowed only before the start, and never once cancelled.
    public static SessionError? CanChange(SessionPhase phase) => phase switch
    {
        SessionPhase.Cancelled => SessionError.SessionCancelled,
        SessionPhase.Scheduled => null,
        _ => SessionError.SessionStarted,
    };

    // Cancelling is allowed until it ends.
    public static SessionError? CanCancel(SessionPhase phase) => phase switch
    {
        SessionPhase.Cancelled => SessionError.SessionCancelled,
        SessionPhase.Ended => SessionError.SessionEnded,
        _ => null,
    };

    // Registering: until the session ends, never once cancelled.
    public static SessionError? CanRegister(SessionPhase phase) => phase switch
    {
        SessionPhase.Cancelled => SessionError.SessionCancelled,
        SessionPhase.Ended => SessionError.SessionEnded,
        _ => null,
    };

    // A new registrant gets a place only if one is free and nobody is already waiting for it.
    public static RegistrationStatus PlaceFor(int registered, int capacity, int waitlisted) =>
        registered < capacity && waitlisted == 0 ? RegistrationStatus.Registered : RegistrationStatus.Waitlisted;

    // How many waiting people to promote: the free places, but only before the start (a place freed
    // after the start stays empty).
    public static int ToPromote(SessionPhase phase, int registered, int capacity, int waitlisted) =>
        phase == SessionPhase.Scheduled ? Math.Clamp(capacity - registered, 0, waitlisted) : 0;

    // When the call room can be entered: from the join window's opening until the end.
    public static (DateTimeOffset From, DateTimeOffset Until) RoomTimes(DateTimeOffset startsAt, int durationMinutes) =>
        (startsAt - JoinOpensBefore, startsAt.AddMinutes(durationMinutes));
}
