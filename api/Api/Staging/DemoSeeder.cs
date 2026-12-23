using Api.Auth;
using Api.Data;
using Api.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Api.Staging;

public record DemoResult(bool AlreadySeeded, int Videos, int Communities);

// Config section "Demo". Outside Development and Staging the seed runs only with Enabled on and a
// Password of its own (an environment variable / Key Vault secret, never the public development one).
public class DemoSettings
{
    public bool Enabled { get; set; }
    public bool SeedOnStartup { get; set; }
    public string AdminEmail { get; set; } = DemoSeeder.AdminEmail;
    public string Password { get; set; } = "";
}

/*
 * `dotnet run --project Api -- seed-demo`, or Demo:SeedOnStartup=true: something to look at on /home.
 * Development and Staging; elsewhere only with Demo:Enabled=true and Demo:Password set (see DemoSettings).
 *
 * - The demo Admin (Demo:AdminEmail, default DemoSeeder.AdminEmail; it must be on the Admin:Emails list),
 *   a Parent with a finished profile, who joins the first four Topic communities.
 * - Three made-up creators (a Mentor, a Specialist and a Mentor) with short bios.
 * - 20 published videos across those communities over the last few days, with like and view counts.
 *   They live only in the database: with the fake video provider, every one plays the sample stream set in
 *   Video:FakeSampleStreamUrl (a public test video). Made-up text only, no personal data.
 * Running it again adds nothing.
 */
public class DemoSeeder(
    AppDbContext db, UserManager<User> users, AdminRoster admins, IHostEnvironment env, TimeProvider time,
    Microsoft.Extensions.Options.IOptions<DemoSettings> settings)
{
    public const string Command = "seed-demo";
    public const string AdminEmail = "admin@village.test";
    public const string Password = "Demo!pass1";

    private static readonly (string Email, string Name, string Role, string Bio)[] Creators =
    [
        ("coach.amara@village.test", "Coach Amara", Role.Mentor, "Mum of three. Sleep, routines and getting out of the door on time."),
        ("dr.lee@village.test", "Dr. Lee (demo)", Role.Specialist, "Children's nurse. Short, practical answers to common questions."),
        ("mentor.tomi@village.test", "Mentor Tomi", Role.Mentor, "Dad of twins. Feeding, play and keeping your cool."),
    ];

    private static readonly string[] Titles =
    [
        "A calm bedtime in 10 minutes", "Three snacks toddlers actually eat", "Bath time without tears", "Getting out of the door by 8",
        "Tummy time ideas for tiny babies", "What to pack in the nappy bag", "Handling a tantrum in the shop", "First foods: where to start",
        "Screen time that feels okay", "Making the nap stick", "Teething: what helped us", "A five-minute tidy-up game",
        "Rainy day play at home", "Swapping the bottle for a cup", "Night feeds: taking turns", "Starting at nursery",
        "Brushing tiny teeth", "Quiet time instead of a nap", "Meal prep for busy weeks", "Looking after yourself, too",
    ];

    public async Task<DemoResult> SeedAsync(CancellationToken ct = default)
    {
        var s = settings.Value;
        var dev = LoadDataSeeder.Allowed(env);
        if (!dev && !s.Enabled)
            throw new InvalidOperationException($"{Command} runs outside Development and Staging only with Demo:Enabled=true.");
        var password = !string.IsNullOrEmpty(s.Password) ? s.Password
            : env.IsDevelopment() ? Password
            : throw new InvalidOperationException("Set Demo:Password (an environment variable) for the demo accounts.");
        if (await db.Users.AnyAsync(u => u.NormalizedEmail == Creators[0].Email.ToUpperInvariant(), ct))
            return new DemoResult(true, 0, 0);

        var now = time.GetUtcNow();
        var topics = await db.Communities.Where(c => c.Kind == CommunityKind.Topic && c.IsActive && c.ArchivedAt == null)
            .OrderBy(c => c.SortOrder).Select(c => c.Id).Take(4).ToListAsync(ct);
        if (topics.Count == 0) throw new InvalidOperationException("No Topic communities to seed into.");

        var admin = await AccountAsync(s.AdminEmail, "Village Admin", Role.Parent, password, now, ct);
        await admins.GrantIfListedAsync(admin);
        var creators = new List<Guid>();
        foreach (var c in Creators)
        {
            var u = await AccountAsync(c.Email, c.Name, c.Role, password, now, ct);
            db.CreatorProfiles.Add(new CreatorProfile { UserId = u.Id, Bio = c.Bio, CreatedAt = now, UpdatedAt = now });
            creators.Add(u.Id);
        }
        foreach (var id in creators.Append(admin.Id))
            foreach (var community in topics)
                if (!await db.CommunityMemberships.AnyAsync(m => m.UserId == id && m.CommunityId == community && m.LeftAt == null, ct))
                    db.CommunityMemberships.Add(new CommunityMembership
                    {
                        Id = Guid.NewGuid(), UserId = id, CommunityId = community, JoinedAt = now.AddDays(-7), Source = MembershipSource.Joined,
                    });

        var rng = new Random(7);
        for (var i = 0; i < Titles.Length; i++)
        {
            var published = now.AddHours(-(i * 5 + rng.Next(0, 4)));
            db.Videos.Add(new Video
            {
                Id = Guid.NewGuid(), UploaderId = creators[i % creators.Count], CommunityId = topics[i % topics.Count],
                ProviderVideoId = $"demo-{i + 1:D2}", Title = Titles[i], Status = VideoStatus.Published, ContentType = "video/mp4",
                DeclaredSizeBytes = 10_000_000, SizeBytes = 10_000_000, DurationSeconds = 60 + rng.Next(0, 240),
                CreatedAt = published.AddHours(-1), UploadExpiresAt = published, UploadedAt = published.AddHours(-1),
                ProcessedAt = published.AddMinutes(-50), SubmittedAt = published.AddMinutes(-50), ReviewedAt = published,
                ReviewedById = admin.Id, PublishedAt = published, LikeCount = rng.Next(0, 40), ViewCount = rng.Next(20, 400),
            });
        }
        await db.SaveChangesAsync(ct);
        return new DemoResult(false, Titles.Length, topics.Count);
    }

    // A verified, active account with a finished profile, or the existing one with that email.
    private async Task<User> AccountAsync(string email, string displayName, string role, string password, DateTimeOffset now, CancellationToken ct)
    {
        if (await users.FindByEmailAsync(email) is { } existing) return existing;
        var user = new User
        {
            UserName = email, Email = email, EmailConfirmed = true, EmailVerifiedAt = now, Status = UserStatus.Active,
            CreatedAt = now, UpdatedAt = now,
        };
        var created = await users.CreateAsync(user, password);
        if (!created.Succeeded) throw new InvalidOperationException("Could not create a demo account: " + string.Join(", ", created.Errors.Select(e => e.Code)));
        await users.AddToRoleAsync(user, role);
        db.Profiles.Add(new Profile
        {
            UserId = user.Id, DisplayName = displayName, DateOfBirth = new DateOnly(1990, 1, 1), ProfileCompletedAt = now, CreatedAt = now, UpdatedAt = now,
        });
        await db.SaveChangesAsync(ct);
        return user;
    }
}
