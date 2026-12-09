using Api.Data.Entities;

namespace Api.Communities;

// Builds the community_membership_events rows. Every place that starts or ends a membership adds
// one in the same save, so the history can't miss a change or record one that didn't happen.
public static class MembershipEvents
{
    public static CommunityMembershipEvent New(
        Guid userId, Guid communityId, MembershipEventType type, MembershipEventCause cause, DateTimeOffset at) =>
        new() { Id = Guid.NewGuid(), UserId = userId, CommunityId = communityId, Type = type, Cause = cause, OccurredAt = at };
}
