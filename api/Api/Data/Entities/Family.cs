namespace Api.Data.Entities;

// One per parent, created the first time the parent opens the family dashboard.
public class Family
{
    public Guid Id { get; set; }
    public Guid OwnerUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public User Owner { get; set; } = null!;
    public ICollection<Child> Children { get; set; } = [];
}

// A child (or expected baby) in a family. No login. Only the birth year and month are kept,
// not the full date of birth; for an expected baby they hold the due month.
public class Child
{
    public Guid Id { get; set; }
    public Guid FamilyId { get; set; }
    public string Nickname { get; set; } = "";
    public int BirthYear { get; set; }
    public int BirthMonth { get; set; }
    public bool IsExpecting { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public Family Family { get; set; } = null!;
}
