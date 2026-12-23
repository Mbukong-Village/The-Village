using Api.Data;
using Api.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Staging;

// How much to seed (config section "LoadData"); the defaults are SPEC.md Sprint 12 "Launch checks".
public class LoadDataSettings
{
    public int Users { get; set; } = 5000;
    public int Posts { get; set; } = 20_000;
    public int Comments { get; set; } = 60_000;
    public int Likes { get; set; } = 40_000;
    // Test logins are {EmailPrefix}-0001@village.test …; tests use their own prefix.
    public string EmailPrefix { get; set; } = "load";
}

public record LoadDataResult(bool AlreadySeeded, int Users, int Families, int Children, int Memberships, int Posts, int Comments, int Likes);

/*
 * `dotnet run --project Api -- seed-load-data` (SPEC.md Sprint 12, "Launch checks"): realistic data for
 * the load test, in Staging or Development only (refused anywhere else, Production above all).
 *
 * - Accounts {prefix}-NNNN@village.test, all verified and active, with the one test password: 80% Parents
 *   (each with a family of 1-3 children), 10% Mentors, 10% Specialists. One password hash is computed and
 *   shared, so seeding doesn't spend minutes hashing.
 * - Each account joins 2-5 Topic communities, busy ones more often (Sleep, Feeding). Monthly groups are
 *   left to the monthly group job, which runs at startup.
 * - Posts, comments and likes spread unevenly: a few busy communities and posts, many quiet ones, over the
 *   last 90 days, by members of the community. Counters (comment_count, like_count) match the rows.
 * - Made-up text only, no personal data. Seeded with a fixed random seed, so runs are repeatable.
 * Running it again adds nothing.
 */
public class LoadDataSeeder(AppDbContext db, IPasswordHasher<User> hasher, IHostEnvironment env, IOptions<LoadDataSettings> settings, TimeProvider time)
{
    public const string Command = "seed-load-data";
    public const string Password = "LoadTest!pass1";
    private const int Batch = 2000;

    private static readonly string[] Openers =
    [
        "Has anyone found a way to", "Any tips on how to", "We've been struggling to", "What worked for you to",
        "Looking for advice: how do you", "Small win today, we managed to", "Does anyone else find it hard to",
    ];
    private static readonly string[] Topics =
    [
        "get a toddler to nap after lunch", "handle the four-month sleep regression", "introduce solid foods",
        "deal with a fussy eater", "start potty training", "manage the morning school run", "balance work and bedtime",
        "cut down screen time", "settle a baby who only sleeps when held", "find time for yourself",
    ];
    private static readonly string[] Replies =
    [
        "Same here, it got easier after a couple of weeks.", "We tried a simple routine and it helped a lot.",
        "Hang in there, you're doing great.", "Our health visitor suggested the same thing.",
        "Thanks for sharing, this is really useful.", "What age did you start?", "Following, we're in the same boat.",
    ];

    public static bool Allowed(IHostEnvironment env) => env.IsStaging() || env.IsDevelopment();

    public async Task<LoadDataResult> SeedAsync(CancellationToken ct = default)
    {
        if (!Allowed(env))
            throw new InvalidOperationException($"{Command} runs only in Staging or Development, not '{env.EnvironmentName}'.");

        var s = settings.Value;
        var firstEmail = EmailFor(s.EmailPrefix, 1);
        if (await db.Users.AnyAsync(u => u.NormalizedEmail == firstEmail.ToUpperInvariant(), ct))
            return new LoadDataResult(true, 0, 0, 0, 0, 0, 0, 0);

        var rng = new Random(42);
        var now = time.GetUtcNow();
        db.ChangeTracker.AutoDetectChangesEnabled = false;

        var roleIds = await db.Roles.ToDictionaryAsync(r => r.Name!, r => r.Id, ct);
        var topics = await db.Communities.Where(c => c.Kind == CommunityKind.Topic && c.IsActive)
            .OrderBy(c => c.SortOrder).Select(c => c.Id).ToListAsync(ct);
        if (topics.Count == 0) throw new InvalidOperationException("No Topic communities to seed into.");
        // Busy first: the first communities are joined and posted in far more (weights 1, 1/2, 1/3, …).
        var weights = Cumulative(topics.Count);

        // ---- accounts, profiles, roles, families, children
        var hash = hasher.HashPassword(new User(), Password);
        var users = new List<(Guid Id, string Role)>();
        int families = 0, children = 0;
        for (var n = 1; n <= s.Users; n++)
        {
            var role = n % 10 == 0 ? Role.Specialist : n % 10 == 5 ? Role.Mentor : Role.Parent;
            var email = EmailFor(s.EmailPrefix, n);
            var user = new User
            {
                Id = Guid.NewGuid(), UserName = email, NormalizedUserName = email.ToUpperInvariant(), Email = email,
                NormalizedEmail = email.ToUpperInvariant(), EmailConfirmed = true, EmailVerifiedAt = now, PasswordHash = hash,
                SecurityStamp = Guid.NewGuid().ToString("N"), ConcurrencyStamp = Guid.NewGuid().ToString(),
                Status = UserStatus.Active, LockoutEnabled = true, CreatedAt = now.AddDays(-rng.Next(1, 365)), UpdatedAt = now,
            };
            db.Users.Add(user);
            db.Add(new Profile
            {
                UserId = user.Id, DisplayName = $"Load {role} {n:D4}", DateOfBirth = new DateOnly(1985 + rng.Next(0, 15), rng.Next(1, 13), rng.Next(1, 28)),
                ProfileCompletedAt = now, CreatedAt = now, UpdatedAt = now,
            });
            db.Add(new UserRole { UserId = user.Id, RoleId = roleIds[role], GrantedAt = now });
            if (role == Role.Parent)
            {
                var family = new Family { Id = Guid.NewGuid(), OwnerUserId = user.Id, CreatedAt = now };
                db.Add(family);
                families++;
                var kids = rng.Next(1, 4);
                for (var c = 0; c < kids; c++)
                {
                    var born = now.AddMonths(-rng.Next(0, 72));
                    db.Add(new Child
                    {
                        Id = Guid.NewGuid(), FamilyId = family.Id, Nickname = $"Kid {c + 1}", BirthYear = born.Year, BirthMonth = born.Month, CreatedAt = now,
                    });
                    children++;
                }
            }
            users.Add((user.Id, role));
            if (n % Batch == 0) await FlushAsync(ct);
        }
        await FlushAsync(ct);

        // ---- Topic memberships: 2-5 each, busy communities more often
        var members = topics.ToDictionary(t => t, _ => new List<Guid>());
        var memberships = 0;
        foreach (var (userId, _) in users)
        {
            var joined = new HashSet<Guid>();
            var want = Math.Min(rng.Next(2, 6), topics.Count);
            while (joined.Count < want) joined.Add(Pick(rng, topics, weights));
            foreach (var community in joined)
            {
                db.Add(new CommunityMembership
                {
                    Id = Guid.NewGuid(), UserId = userId, CommunityId = community, JoinedAt = now.AddDays(-rng.Next(1, 90)), Source = MembershipSource.Joined,
                });
                members[community].Add(userId);
                if (++memberships % Batch == 0) await FlushAsync(ct);
            }
        }
        await FlushAsync(ct);

        // ---- posts by members over the last 90 days, then comments and likes; posts are written last,
        // with their counters already set to match the rows.
        var postable = topics.Where(t => members[t].Count > 0).ToList();
        var postableWeights = Cumulative(postable.Count);
        var posts = new List<Post>(s.Posts);
        for (var i = 0; i < s.Posts; i++)
        {
            var community = Pick(rng, postable, postableWeights);
            var at = now.AddMinutes(-rng.Next(1, 90 * 24 * 60));
            posts.Add(new Post
            {
                Id = Guid.NewGuid(), CommunityId = community, AuthorId = members[community][rng.Next(members[community].Count)],
                Body = $"{Openers[rng.Next(Openers.Length)]} {Topics[rng.Next(Topics.Length)]}?", Status = ContentStatus.Published,
                CreatedAt = at, SubmittedAt = at, ReviewedAt = at,
            });
        }

        // Busy posts get most comments and likes: weight 1/(rank+1) over a shuffled order.
        var order = posts.OrderBy(_ => rng.Next()).ToList();
        var postWeights = Cumulative(order.Count);
        var comments = new List<PostComment>(s.Comments);
        for (var i = 0; i < s.Comments && order.Count > 0; i++)
        {
            var post = Pick(rng, order, postWeights);
            var who = members[post.CommunityId];
            var at = post.CreatedAt.AddMinutes(rng.Next(1, 600));
            comments.Add(new PostComment
            {
                Id = Guid.NewGuid(), PostId = post.Id, AuthorId = who[rng.Next(who.Count)],
                Body = Replies[rng.Next(Replies.Length)], Status = ContentStatus.Published, CreatedAt = at < now ? at : now,
            });
            post.CommentCount++;
        }

        var liked = new HashSet<(Guid, Guid)>();
        var likes = new List<PostLike>(s.Likes);
        for (var tries = 0; likes.Count < s.Likes && tries < s.Likes * 3 && order.Count > 0; tries++)
        {
            var post = Pick(rng, order, postWeights);
            var who = members[post.CommunityId];
            var user = who[rng.Next(who.Count)];
            if (!liked.Add((post.Id, user))) continue;
            likes.Add(new PostLike { PostId = post.Id, UserId = user, CreatedAt = now });
            post.LikeCount++;
        }

        await AddInBatchesAsync(posts, ct);
        await AddInBatchesAsync(comments, ct);
        await AddInBatchesAsync(likes, ct);

        return new LoadDataResult(false, users.Count, families, children, memberships, posts.Count, comments.Count, likes.Count);
    }

    public static string EmailFor(string prefix, int n) => $"{prefix}-{n:D4}@village.test";

    private async Task AddInBatchesAsync<T>(List<T> rows, CancellationToken ct) where T : class
    {
        foreach (var chunk in rows.Chunk(Batch))
        {
            db.AddRange(chunk);
            await FlushAsync(ct);
        }
    }

    private async Task FlushAsync(CancellationToken ct)
    {
        db.ChangeTracker.DetectChanges();
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    // Running totals of the weights 1, 1/2, 1/3, …: the first items are picked far more often.
    private static double[] Cumulative(int count)
    {
        var sums = new double[count];
        for (var i = 0; i < count; i++) sums[i] = (i == 0 ? 0 : sums[i - 1]) + 1.0 / (i + 1);
        return sums;
    }

    private static T Pick<T>(Random rng, IReadOnlyList<T> items, double[] cumulative)
    {
        var i = Array.BinarySearch(cumulative, rng.NextDouble() * cumulative[^1]);
        return items[Math.Min(i < 0 ? ~i : i, items.Count - 1)];
    }
}
