using System.Collections.Concurrent;

namespace Api.Calls;

// An in-memory call service for development and tests: rooms, people and tokens live in this object.
// Tests read it back (RoleIn, IsValidToken, RoomExists) and make the next call fail with FailNext.
public class FakeCallProvider(TimeProvider time) : ICallProvider
{
    private readonly ConcurrentDictionary<string, Room> _rooms = new();
    private readonly ConcurrentDictionary<string, byte> _users = new();
    private readonly ConcurrentDictionary<string, (string UserId, DateTimeOffset ExpiresAt, DateTimeOffset IssuedAt)> _tokens = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _revokedAt = new();
    private int _failNext;

    private sealed class Room(DateTimeOffset from, DateTimeOffset until)
    {
        public DateTimeOffset ValidFrom { get; set; } = from;
        public DateTimeOffset ValidUntil { get; set; } = until;
        public ConcurrentDictionary<string, CallRole> Participants { get; } = new();
    }

    // ---- Test controls ----

    // The next call (any method) throws CallProviderUnavailableException.
    public void FailNext() => Interlocked.Exchange(ref _failNext, 1);
    public bool RoomExists(string roomId) => _rooms.ContainsKey(roomId);
    public (DateTimeOffset ValidFrom, DateTimeOffset ValidUntil)? RoomTimes(string roomId) =>
        _rooms.TryGetValue(roomId, out var r) ? (r.ValidFrom, r.ValidUntil) : null;
    public CallRole? RoleIn(string roomId, string callUserId) =>
        _rooms.TryGetValue(roomId, out var r) && r.Participants.TryGetValue(callUserId, out var role) ? role : null;
    public int UserCount => _users.Count;

    // A token works if it was issued here, hasn't expired, and wasn't issued before a revoke.
    public bool IsValidToken(string token) =>
        _tokens.TryGetValue(token, out var t) && t.ExpiresAt > time.GetUtcNow()
        && !(_revokedAt.TryGetValue(t.UserId, out var revoked) && t.IssuedAt <= revoked);

    public string? UserOfToken(string token) => _tokens.TryGetValue(token, out var t) ? t.UserId : null;

    // ---- ICallProvider ----

    public Task<string> CreateRoomAsync(DateTimeOffset validFrom, DateTimeOffset validUntil, CancellationToken ct = default)
    {
        MaybeFail();
        CallTokenLifetime.CheckRoomTimes(validFrom, validUntil);
        var id = Random.Shared.NextInt64(1, long.MaxValue).ToString();
        _rooms[id] = new Room(validFrom, validUntil);
        return Task.FromResult(id);
    }

    public Task UpdateRoomAsync(string roomId, DateTimeOffset validFrom, DateTimeOffset validUntil, CancellationToken ct = default)
    {
        MaybeFail();
        CallTokenLifetime.CheckRoomTimes(validFrom, validUntil);
        var room = Get(roomId);
        room.ValidFrom = validFrom;
        room.ValidUntil = validUntil;
        return Task.CompletedTask;
    }

    public Task DeleteRoomAsync(string roomId, CancellationToken ct = default)
    {
        MaybeFail();
        _rooms.TryRemove(roomId, out _);
        return Task.CompletedTask;
    }

    public Task<string> CreateUserAsync(CancellationToken ct = default)
    {
        MaybeFail();
        var id = $"8:acs:fake_{Guid.NewGuid()}";
        _users[id] = 0;
        return Task.FromResult(id);
    }

    public Task SetParticipantAsync(string roomId, string callUserId, CallRole role, CancellationToken ct = default)
    {
        MaybeFail();
        KnownUser(callUserId);
        Get(roomId).Participants[callUserId] = role;
        return Task.CompletedTask;
    }

    public Task RemoveParticipantAsync(string roomId, string callUserId, CancellationToken ct = default)
    {
        MaybeFail();
        Get(roomId).Participants.TryRemove(callUserId, out _);
        return Task.CompletedTask;
    }

    public Task<CallToken> IssueTokenAsync(string callUserId, TimeSpan lifetime, CancellationToken ct = default)
    {
        MaybeFail();
        var minutes = CallTokenLifetime.Minutes(lifetime);
        KnownUser(callUserId);
        var now = time.GetUtcNow();
        var token = $"fake-call-token-{Guid.NewGuid():N}";
        _tokens[token] = (callUserId, now.AddMinutes(minutes), now);
        return Task.FromResult(new CallToken(token, now.AddMinutes(minutes)));
    }

    public Task RevokeTokensAsync(string callUserId, CancellationToken ct = default)
    {
        MaybeFail();
        KnownUser(callUserId);
        _revokedAt[callUserId] = time.GetUtcNow();
        return Task.CompletedTask;
    }

    private void MaybeFail()
    {
        if (Interlocked.Exchange(ref _failNext, 0) == 1) throw new CallProviderUnavailableException("The fake call service was told to fail.");
    }

    // Like the real service, an unknown room or person is refused (a bug in our code, not the caller's).
    private Room Get(string roomId) =>
        _rooms.TryGetValue(roomId, out var r) ? r : throw new CallProviderUnavailableException("The room doesn't exist.");

    private void KnownUser(string callUserId)
    {
        if (!_users.ContainsKey(callUserId)) throw new CallProviderUnavailableException("The call identity doesn't exist.");
    }
}
