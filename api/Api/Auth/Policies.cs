namespace Api.Auth;

public static class Policies
{
    public const string AdminOnly = "AdminOnly";
    public const string ParentOnly = "ParentOnly";
    // Moderators and Admins: the review queue and other moderation.
    public const string ModeratorOnly = "ModeratorOnly";
    // Anyone with a community role: Parents, Mentors, Specialists, and staff. A Mentor or Specialist
    // still waiting for approval has no role yet, so they can't use communities.
    public const string CommunityMember = "CommunityMember";
}
