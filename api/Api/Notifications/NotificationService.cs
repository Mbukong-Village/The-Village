using System.Text.Json;
using Api.Data;
using Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Api.Notifications;

public record NotificationView(Guid Id, string Kind, Guid? VideoId, Guid? SessionId, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);

public record NotificationPage(IReadOnlyList<NotificationView> Items, int Unread);

// In-app notifications (the minimal "bell"). Add puts a row in the caller's unit of work, so it's saved
// in the same transaction as the change it reports. Rows hold a kind and a video id, never text.
public class NotificationService(AppDbContext db, TimeProvider time)
{
    public const int PageSize = 50;

    public void Add(Guid userId, NotificationKind kind, Guid? videoId = null) =>
        db.Notifications.Add(new Notification { Id = Guid.NewGuid(), UserId = userId, Kind = kind, VideoId = videoId, CreatedAt = time.GetUtcNow() });

    // A session notice: in-app, and marked to be emailed too (sent later by the email dispatcher).
    public void AddForSession(Guid userId, NotificationKind kind, Guid sessionId) =>
        db.Notifications.Add(new Notification
        {
            Id = Guid.NewGuid(), UserId = userId, Kind = kind, SessionId = sessionId, Email = true, CreatedAt = time.GetUtcNow(),
        });

    public async Task<NotificationPage> MineAsync(Guid userId, CancellationToken ct = default)
    {
        var rows = await db.Notifications.AsNoTracking().Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id).Take(PageSize).ToListAsync(ct);
        var unread = await db.Notifications.CountAsync(n => n.UserId == userId && n.ReadAt == null, ct);
        return new NotificationPage(rows.Select(n => new NotificationView(
            n.Id, JsonNamingPolicy.CamelCase.ConvertName(n.Kind.ToString()), n.VideoId, n.SessionId, n.CreatedAt, n.ReadAt)).ToList(), unread);
    }

    // Marks one of your own notifications read. Someone else's is "not found". Harmless to repeat.
    public async Task<bool> MarkReadAsync(Guid userId, Guid id, CancellationToken ct = default)
    {
        if (!await db.Notifications.AnyAsync(n => n.Id == id && n.UserId == userId, ct)) return false;
        var now = time.GetUtcNow();
        await db.Notifications.Where(n => n.Id == id && n.UserId == userId && n.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), ct);
        return true;
    }
}
