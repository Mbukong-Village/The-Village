namespace Api.Data.Entities;

public enum RoleRequestStatus { Pending, Approved, Rejected }

// A Mentor or Specialist role picked at sign-up, waiting for an Admin's decision.
public class RoleRequest
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid RoleId { get; set; }
    public RoleRequestStatus Status { get; set; } = RoleRequestStatus.Pending;
    public Guid? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public User User { get; set; } = null!;
    public Role Role { get; set; } = null!;
}
