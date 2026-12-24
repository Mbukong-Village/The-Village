using Api.Auth;
using Api.Data;
using Api.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Api.Staging;

// What this run added; all zero when everything was already there.
public record DemoResult(int TopicVideos, int Communities, int Month6Videos, bool ChildAdded)
{
    public bool AlreadySeeded => TopicVideos == 0 && Month6Videos == 0 && !ChildAdded;
}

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
 * - A demo child, 6 months old today, in the Admin's family, so the monthly group job puts the Admin in
 *   Month 6; and 8 published Month 6 videos, each labelled as an AI-generated demo in its title and
 *   description. (Next month the child is 7 months old and the Admin moves to Month 7, as for any parent.)
 * They live only in the database: with the fake video provider, every one plays the sample stream set in
 * Video:FakeSampleStreamUrl (a public test video). Made-up text only, no personal data.
 * Each part is added only if it's missing, so running it again adds only what a newer version brought.
 */
public class DemoSeeder(
    AppDbContext db, UserManager<User> users, AdminRoster admins, IHostEnvironment env, TimeProvider time,
    Microsoft.Extensions.Options.IOptions<DemoSettings> settings, Api.Cohorts.CohortService cohorts)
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

    public const string AiLabel = "AI-generated demo video: made-up content for trying the app, not advice.";
    public const string ChildNickname = "Demo baby";

    // Month 6 topics (titles end with "(AI demo)" so the label shows on the feed card).
    private static readonly (string Title, string About)[] Month6 =
    [
        ("Rolling over: what to expect at 6 months (AI demo)", "Back to tummy, tummy to back, and how to give them room to practise."),
        ("First tastes: starting solids at 6 months (AI demo)", "Signs of readiness, first foods and keeping it relaxed."),
        ("The 6-month sleep shuffle (AI demo)", "Why naps change around now and a simple routine to try."),
        ("Sitting up with support (AI demo)", "Play ideas that build balance and core strength."),
        ("Teething at 6 months: soothing ideas (AI demo)", "Cool teething rings, gentle gum rubs and when to ask for help."),
        ("Babbling and first sounds (AI demo)", "Talking back and forth, songs and naming everyday things."),
        ("Baby-led weaning or purées? (AI demo)", "Both can work: what each looks like at the table."),
        ("Separation and new faces (AI demo)", "Why babies start to notice strangers, and small ways to help."),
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
        var now = time.GetUtcNow();
        var topics = await db.Communities.Where(c => c.Kind == CommunityKind.Topic && c.IsActive && c.ArchivedAt == null)
            .OrderBy(c => c.SortOrder).Select(c => c.Id).Take(4).ToListAsync(ct);
        if (topics.Count == 0) throw new InvalidOperationException("No Topic communities to seed into.");

        var (admin, _) = await AccountAsync(s.AdminEmail, "Village Admin", Role.Parent, password, now, ct);
        await admins.GrantIfListedAsync(admin);
        var creators = new List<Guid>();
        foreach (var c in Creators)
        {
            var (u, created) = await AccountAsync(c.Email, c.Name, c.Role, password, now, ct);
            if (created) db.CreatorProfiles.Add(new CreatorProfile { UserId = u.Id, Bio = c.Bio, CreatedAt = now, UpdatedAt = now });
            creators.Add(u.Id);
        }
        foreach (var id in creators.Append(admin.Id))
            foreach (var community in topics)
                if (!await db.CommunityMemberships.AnyAsync(m => m.UserId == id && m.CommunityId == community && m.LeftAt == null, ct))
                    db.CommunityMemberships.Add(new CommunityMembership
                    {
                        Id = Guid.NewGuid(), UserId = id, CommunityId = community, JoinedAt = now.AddDays(-7), Source = MembershipSource.Joined,
                    });
        await db.SaveChangesAsync(ct);

        // ---- 20 Topic videos
        var rng = new Random(7);
        var topicVideos = 0;
        if (!await db.Videos.AnyAsync(v => v.ProviderVideoId == "demo-01", ct))
        {
            for (var i = 0; i < Titles.Length; i++)
            {
                var published = now.AddHours(-(i * 5 + rng.Next(0, 4)));
                db.Videos.Add(DemoVideo($"demo-{i + 1:D2}", creators[i % creators.Count], topics[i % topics.Count], Titles[i], null, published, admin.Id, rng));
            }
            topicVideos = Titles.Length;
            await db.SaveChangesAsync(ct);
        }

        // ---- The Admin's family: a 6-month-old, so the Admin joins Month 6
        var family = await db.Families.SingleOrDefaultAsync(f => f.OwnerUserId == admin.Id, ct);
        if (family is null)
        {
            family = new Family { Id = Guid.NewGuid(), OwnerUserId = admin.Id, CreatedAt = now };
            db.Families.Add(family);
        }
        var childAdded = false;
        if (!await db.Children.AnyAsync(c => c.FamilyId == family.Id, ct))
        {
            var born = now.AddMonths(-6);
            db.Children.Add(new Child { Id = Guid.NewGuid(), FamilyId = family.Id, Nickname = ChildNickname, BirthYear = born.Year, BirthMonth = born.Month, CreatedAt = now });
            childAdded = true;
        }
        await db.SaveChangesAsync(ct);
        await cohorts.ReconcileAsync(family.Id, ct);

        // ---- 8 AI-labelled Month 6 videos
        var month6Videos = 0;
        var month6 = await db.Communities.Where(c => c.Key == "month-6").Select(c => (Guid?)c.Id).SingleOrDefaultAsync(ct);
        if (month6 is { } m6 && !await db.Videos.AnyAsync(v => v.ProviderVideoId == "demo-ai-01", ct))
        {
            for (var i = 0; i < Month6.Length; i++)
            {
                var published = now.AddHours(-(i * 3 + 1));
                db.Videos.Add(DemoVideo($"demo-ai-{i + 1:D2}", creators[(i + 1) % creators.Count], m6, Month6[i].Title,
                    $"{AiLabel} {Month6[i].About}", published, admin.Id, rng));
            }
            month6Videos = Month6.Length;
            await db.SaveChangesAsync(ct);
        }
        return new DemoResult(topicVideos, topicVideos > 0 ? topics.Count : 0, month6Videos, childAdded);
    }

    private static Video DemoVideo(string providerId, Guid uploader, Guid community, string title, string? description,
        DateTimeOffset published, Guid reviewer, Random rng) => new()
    {
        Id = Guid.NewGuid(), UploaderId = uploader, CommunityId = community, ProviderVideoId = providerId, Title = title,
        Description = description, Status = VideoStatus.Published, ContentType = "video/mp4",
        DeclaredSizeBytes = 10_000_000, SizeBytes = 10_000_000, DurationSeconds = 60 + rng.Next(0, 240),
        CreatedAt = published.AddHours(-1), UploadExpiresAt = published, UploadedAt = published.AddHours(-1),
        ProcessedAt = published.AddMinutes(-50), SubmittedAt = published.AddMinutes(-50), ReviewedAt = published,
        ReviewedById = reviewer, PublishedAt = published, LikeCount = rng.Next(0, 40), ViewCount = rng.Next(20, 400),
    };

    // A verified, active account with a finished profile, or the existing one with that email.
    private async Task<(User User, bool Created)> AccountAsync(string email, string displayName, string role, string password, DateTimeOffset now, CancellationToken ct)
    {
        if (await users.FindByEmailAsync(email) is { } existing) return (existing, false);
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
        return (user, true);
    }
}
