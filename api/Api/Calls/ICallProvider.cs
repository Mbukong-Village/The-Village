namespace Api.Calls;

// The only code that talks to the call service (SPEC.md Sprint 6, "Joining"). Each session has one
// invite-only room: only people added here can enter it, so the room is the access control. Tokens are
// for calls only ("voip"), never chat. Implementations: AcsCallProvider (Azure Communication Services)
// and FakeCallProvider (development and tests). There is deliberately no recording method: sessions
// are never recorded.
public interface ICallProvider
{
    // Creates a room that can be entered between the two times; returns its id.
    Task<string> CreateRoomAsync(DateTimeOffset validFrom, DateTimeOffset validUntil, CancellationToken ct = default);

    // Moves a room's times (the session was rescheduled or lengthened).
    Task UpdateRoomAsync(string roomId, DateTimeOffset validFrom, DateTimeOffset validUntil, CancellationToken ct = default);

    // Deletes a room. Deleting one that isn't there is not an error.
    Task DeleteRoomAsync(string roomId, CancellationToken ct = default);

    // Creates a call identity for one person (kept on their registration); returns its id.
    Task<string> CreateUserAsync(CancellationToken ct = default);

    // Adds a person to a room with a role, or changes their role if they're already in it.
    Task SetParticipantAsync(string roomId, string callUserId, CallRole role, CancellationToken ct = default);

    // Takes a person out of a room. Taking out someone who isn't in it is not an error.
    Task RemoveParticipantAsync(string roomId, string callUserId, CancellationToken ct = default);

    // A calls-only token for the person, valid for the lifetime given (whole minutes, 60 to 1,439).
    Task<CallToken> IssueTokenAsync(string callUserId, TimeSpan lifetime, CancellationToken ct = default);

    // Revokes every token the person has been given (the service can take up to 15 minutes).
    Task RevokeTokensAsync(string callUserId, CancellationToken ct = default);
}

// Presenter: the host (can mute and remove). Attendee: speaks and shares video. Consumer: a muted
// attendee, who can only listen and watch.
public enum CallRole { Presenter, Attendee, Consumer }

// Returned to the one person it's for and never logged or stored.
public record CallToken(string Token, DateTimeOffset ExpiresAt);

// The call service couldn't be reached or refused the request: the endpoints answer 502 CallServiceUnavailable.
public class CallProviderUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

public static class CallTokenLifetime
{
    // The service's limits for a token's lifetime.
    public static readonly TimeSpan Min = TimeSpan.FromMinutes(60);
    public static readonly TimeSpan Max = TimeSpan.FromMinutes(1439);

    public static int Minutes(TimeSpan lifetime)
    {
        if (lifetime < Min || lifetime > Max || lifetime.Ticks % TimeSpan.TicksPerMinute != 0)
            throw new ArgumentOutOfRangeException(nameof(lifetime), "A call token's lifetime must be whole minutes from 60 to 1,439.");
        return (int)lifetime.TotalMinutes;
    }

    // Rooms can be valid for at most 180 days.
    public static readonly TimeSpan MaxRoomValidity = TimeSpan.FromDays(180);

    public static void CheckRoomTimes(DateTimeOffset validFrom, DateTimeOffset validUntil)
    {
        if (validUntil <= validFrom || validUntil - validFrom > MaxRoomValidity)
            throw new ArgumentOutOfRangeException(nameof(validUntil), "A room must end after it starts, and within 180 days.");
    }
}
