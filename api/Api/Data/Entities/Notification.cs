namespace Api.Data.Entities;

// What a notification is about. The web app turns each kind into its own sentence; no text written by
// anyone is stored here.
public enum NotificationKind
{
    VideoApproved, VideoRejected, VideoRemoved, VideoRestored, VideoFailed, ReviewQueueStale, VideoCommented,
    SessionReminder24h, SessionReminder15m, SessionPlaceOpened, SessionChanged, SessionCancelled,
    MentorApplicationReceived, MentorApplicationInReview, MentorApplicationApproved, MentorApplicationRejected,
    MentorApplicationSuspended, MentorApplicationReinstated,
}

// An in-app notification for one person (the minimal "bell" from Sprint 4's plans). Deleted with the
// person; VideoId and SessionId are cleared if that row goes. Email: also send it by email (session
// notices); the dispatcher sets EmailedAt once sent, after the notification is saved.
public class Notification
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public NotificationKind Kind { get; set; }
    public Guid? VideoId { get; set; }
    public Guid? SessionId { get; set; }
    public Guid? MentorApplicationId { get; set; }
    public bool Email { get; set; }
    public DateTimeOffset? EmailedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}
