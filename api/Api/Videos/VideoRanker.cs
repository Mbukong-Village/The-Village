namespace Api.Videos;

// One video the feed could show: just what ranking needs.
public record RankCandidate(Guid VideoId, Guid CommunityId, DateTimeOffset PublishedAt);

// Orders a parent's feed (SPEC.md Sprint 5, "The video feed"). The feed applies every filter first
// (membership, blocks, seen, reports) and pages through the order returned here, so a ranker only
// decides order. It must give the same order for the same candidates, whatever order they arrive in.
// FairMixRanker is the default; Sprint 8 recommendations can replace it.
public interface IVideoRanker
{
    IReadOnlyList<RankCandidate> Rank(Guid viewerId, IReadOnlyList<RankCandidate> candidates);
}

// Newest first, but no community fills more than MaxPerWindow of any Window videos in a row. When the
// next newest would break that, the newest video that doesn't is taken instead; the skipped one comes as
// soon as it's allowed. When nothing is allowed (only busy communities have videos left), the newest is
// taken anyway, so the feed never ends early. Ties on time go by id.
public class FairMixRanker : IVideoRanker
{
    public const int Window = 10;
    public const int MaxPerWindow = 3;

    public IReadOnlyList<RankCandidate> Rank(Guid viewerId, IReadOnlyList<RankCandidate> candidates)
    {
        // Each community's videos, newest first.
        var queues = candidates
            .GroupBy(c => c.CommunityId)
            .Select(g => new Queue<RankCandidate>(g.OrderByDescending(c => c.PublishedAt).ThenByDescending(c => c.VideoId)))
            .ToList();
        var result = new List<RankCandidate>(candidates.Count);
        var inWindow = new Dictionary<Guid, int>();   // per community, among the last Window - 1 placed

        while (result.Count < candidates.Count)
        {
            Queue<RankCandidate>? best = null, bestAllowed = null;
            foreach (var q in queues)
            {
                if (q.Count == 0) continue;
                if (best is null || Newer(q.Peek(), best.Peek())) best = q;
                if (inWindow.GetValueOrDefault(q.Peek().CommunityId) < MaxPerWindow
                    && (bestAllowed is null || Newer(q.Peek(), bestAllowed.Peek()))) bestAllowed = q;
            }
            var next = (bestAllowed ?? best)!.Dequeue();
            result.Add(next);

            inWindow[next.CommunityId] = inWindow.GetValueOrDefault(next.CommunityId) + 1;
            if (result.Count >= Window)
            {
                var leaving = result[^Window].CommunityId;   // the oldest of the last Window - 1 after this one
                inWindow[leaving]--;
            }
        }
        return result;
    }

    private static bool Newer(RankCandidate a, RankCandidate b) =>
        a.PublishedAt > b.PublishedAt || (a.PublishedAt == b.PublishedAt && a.VideoId.CompareTo(b.VideoId) > 0);
}
