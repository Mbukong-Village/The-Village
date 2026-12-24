namespace Api.Data.Entities;

// The Family Assistant (SPEC.md Sprint 11). Conversations are only their parent's: nobody else reads
// them, and their text is never logged, audited or put in notifications.

// One version of the assistant's system prompt. Versions are never edited; exactly one is active.
public class AssistantPrompt
{
    public const int MaxTextLength = 8000;

    public Guid Id { get; set; }
    public int Version { get; set; }
    public string Text { get; set; } = "";
    public bool IsActive { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

// A parent's conversation, about one child (only its age range is ever sent) or general (no child).
public class AssistantConversation
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? ChildId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastMessageAt { get; set; }
}

public enum AssistantRole { User, Assistant }

// What happened to a question: set on every Assistant message, never on a User one.
public enum AssistantOutcome { Answered, Uncited, NoResources, SafeGuidance, Blocked, Unavailable }

public enum AssistantFeedback { Helpful, NotHelpful }

public class AssistantMessage
{
    // Questions are up to 1,000 characters (checked in code); answers are cut to 2,000.
    public const int MaxTextLength = 2000;
    public const int MaxFeedbackReasonLength = 20;

    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public AssistantRole Role { get; set; }
    public string Text { get; set; } = "";
    public AssistantOutcome? Outcome { get; set; }
    // Danger topic codes ("emergency", "self_harm", ...), only for SafeGuidance.
    public string[]? SafetyTopics { get; set; }
    // The prompt version the AI call used (only when one was made).
    public int? PromptVersion { get; set; }
    public Guid[] CitedResourceIds { get; set; } = [];
    public AssistantFeedback? Feedback { get; set; }
    // From a fixed list (wrong, unsafe, not_relevant, unclear), never free text; only with NotHelpful.
    public string? FeedbackReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
