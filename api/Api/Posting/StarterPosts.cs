using System.Security.Cryptography;
using System.Text;
using Api.Audit;
using Api.Data;
using Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Api.Posting;

public record StarterPostsResult(int Communities, int Added, int Updated = 0);

/*
 * `dotnet run --project Api -- seed-starter-posts`: three Community Team posts in every active Topic
 * community, so testers don't find empty rooms. Each post's id comes from its community and number,
 * so running it again adds only what's missing: nothing, unless a new Topic community was added (or a
 * starter post was purged after being deleted). Starter posts still holding the first "[PLACEHOLDER]"
 * drafts get the current text, unless someone edited or deleted them.
 */
public class StarterPosts(AppDbContext db, AuditLog audit, TimeProvider time)
{
    public const string Command = "seed-starter-posts";

    private static readonly Func<string, string>[] Texts =
    [
        name => $"Welcome to {name}! This is a space to ask questions, share what's worked for your family and support each other. Say hello below: how old are your little ones, and what brought you here?",
        _ => "What's one thing you wish someone had told you sooner? Share it in the comments. Your tip could be exactly what another parent needs today.",
        _ => "A quick reminder of our house rules: be kind, keep your children's names, photos and personal details private, and use Report if anything doesn't feel right. Our moderators will take a look.",
    ];

    public static Guid IdFor(Guid communityId, int n)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"starter-post:{communityId:N}:{n}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    public async Task<StarterPostsResult> SeedAsync(CancellationToken ct = default)
    {
        var topics = await db.Communities.AsNoTracking()
            .Where(c => c.Kind == CommunityKind.Topic && c.IsActive && c.ArchivedAt == null)
            .Select(c => new { c.Id, c.Name }).ToListAsync(ct);
        var wanted = topics.SelectMany(c => Texts.Select((text, i) => (c.Id, N: i + 1, Body: text(c.Name)))).ToList();
        var ids = wanted.Select(w => IdFor(w.Id, w.N)).ToList();
        var existing = (await db.Posts.Where(p => ids.Contains(p.Id)).Select(p => p.Id).ToListAsync(ct)).ToHashSet();

        // First drafts nobody has touched get the current text.
        var bodies = wanted.ToDictionary(w => IdFor(w.Id, w.N), w => w.Body);
        var drafts = await db.Posts
            .Where(p => ids.Contains(p.Id) && p.Body.StartsWith(JourneySeed.Marker) && p.EditedAt == null && p.DeletedAt == null)
            .ToListAsync(ct);
        foreach (var post in drafts) post.Body = bodies[post.Id];

        // The first post is the newest, so it sits at the top of the feed.
        var now = time.GetUtcNow();
        var added = 0;
        foreach (var w in wanted.Where(w => !existing.Contains(IdFor(w.Id, w.N))))
        {
            db.Posts.Add(new Post
            {
                Id = IdFor(w.Id, w.N), CommunityId = w.Id, AuthorId = TeamAccount.Id, Body = w.Body,
                Status = ContentStatus.Published, CreatedAt = now.AddMinutes(-w.N),
            });
            added++;
        }
        // Run by the app's operators, not an Admin in the app, so there's no actor.
        if (added > 0 || drafts.Count > 0)
            audit.Record(null, AuditActions.StarterPostsSeeded, details: new { communities = topics.Count, added, updated = drafts.Count });
        await db.SaveChangesAsync(ct);
        return new StarterPostsResult(topics.Count, added, drafts.Count);
    }
}
