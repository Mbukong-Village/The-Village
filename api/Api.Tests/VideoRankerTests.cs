using Api.Videos;

namespace Api.Tests;

// The default feed order (SPEC.md Sprint 5, "The video feed"): newest first, no community more than 3 of
// any 10 in a row unless nothing else is left to show.
public class VideoRankerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly Guid Viewer = Guid.NewGuid();
    private readonly FairMixRanker _ranker = new();

    private static List<RankCandidate> Videos(Guid community, int count, int startMinute, int stepMinutes = 1) =>
        Enumerable.Range(0, count).Select(i => new RankCandidate(Guid.NewGuid(), community, T0.AddMinutes(startMinute + i * stepMinutes))).ToList();

    [Fact]
    public void Nothing_GivesNothing() => Assert.Empty(_ranker.Rank(Viewer, []));

    [Fact]
    public void WhenCommunitiesTakeTurns_ItIsSimplyNewestFirst()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid(); var c = Guid.NewGuid();
        var all = Videos(a, 10, 0, 3).Concat(Videos(b, 10, 1, 3)).Concat(Videos(c, 10, 2, 3)).ToList();
        Assert.Equal(all.OrderByDescending(v => v.PublishedAt).Select(v => v.VideoId), _ranker.Rank(Viewer, all).Select(v => v.VideoId));
    }

    [Fact]
    public void ABusyCommunity_GetsAtMost3OfAny10_WhileOthersHaveVideosLeft()
    {
        var busy = Guid.NewGuid();
        // The busy community posted the 20 newest; four others have 10 older ones each. (With fewer than
        // four communities in all, 3 of any 10 can't be kept: see the random test below.)
        var all = Videos(busy, 20, 1000).Concat(Enumerable.Range(0, 4).SelectMany(i => Videos(Guid.NewGuid(), 10, i * 100))).ToList();
        var order = _ranker.Rank(Viewer, all);

        // The first ten: the busy community's 3 newest, then the newest of the rest.
        Assert.Equal(3, order.Take(10).Count(v => v.CommunityId == busy));
        Assert.Equal(all.Where(v => v.CommunityId == busy).OrderByDescending(v => v.PublishedAt).Take(3).Select(v => v.VideoId),
            order.Take(3).Select(v => v.VideoId));
        // Through the first 30, while all four others still have plenty, every 10 in a row holds at most 3
        // from the busy community. (Near the end, with fewer than four communities left, the rule bends.)
        for (var start = 0; start + 10 <= 30; start++)
            Assert.True(order.Skip(start).Take(10).Count(v => v.CommunityId == busy) <= 3, $"window at {start}");
        // Then the rest of the busy community follows, so nothing is lost.
        Assert.Equal(all.Count, order.Count);
    }

    [Fact]
    public void OneCommunityOnly_StillShowsEverything_NewestFirst()
    {
        var only = Videos(Guid.NewGuid(), 25, 0);
        Assert.Equal(only.OrderByDescending(v => v.PublishedAt).Select(v => v.VideoId), _ranker.Rank(Viewer, only).Select(v => v.VideoId));
    }

    [Fact]
    public void TheOrder_DoesntDependOnTheInputOrder_AndTiesGoById()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid();
        var same = T0.AddHours(1);
        var all = Videos(a, 8, 0).Concat(Videos(b, 8, 0))
            .Concat(Enumerable.Range(0, 4).Select(_ => new RankCandidate(Guid.NewGuid(), a, same))).ToList();
        var first = _ranker.Rank(Viewer, all).Select(v => v.VideoId).ToList();
        for (var seed = 1; seed <= 5; seed++)
            Assert.Equal(first, _ranker.Rank(Viewer, all.OrderBy(_ => new Random(seed).Next()).ToList()).Select(v => v.VideoId));
    }

    // Random feeds, checked against the rule itself: everything appears once; each community stays newest
    // first; and a 4th video from one community in 10 appears only when no other community could go there.
    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public void RandomFeeds_FollowTheRule(int seed)
    {
        var random = new Random(seed);
        var communities = Enumerable.Range(0, random.Next(1, 8)).Select(_ => Guid.NewGuid()).ToList();
        var all = Enumerable.Range(0, random.Next(0, 200)).Select(_ =>
            new RankCandidate(Guid.NewGuid(), communities[random.Next(communities.Count)], T0.AddMinutes(random.Next(0, 5000)))).ToList();
        var order = _ranker.Rank(Viewer, all);

        Assert.Equal(all.Select(v => v.VideoId).Order(), order.Select(v => v.VideoId).Order());
        foreach (var g in order.GroupBy(v => v.CommunityId))
            Assert.Equal(g.OrderByDescending(v => v.PublishedAt).ThenByDescending(v => v.VideoId), g);

        for (var i = 0; i < order.Count; i++)
        {
            var before = order.Skip(Math.Max(0, i - 9)).Take(Math.Min(i, 9)).ToList();
            int Count(Guid c) => before.Count(v => v.CommunityId == c);
            if (Count(order[i].CommunityId) < 3) continue;
            // Every other community with videos still to come was also at 3.
            var waiting = order.Skip(i + 1).Select(v => v.CommunityId).Distinct().Where(c => c != order[i].CommunityId);
            Assert.All(waiting, c => Assert.True(Count(c) >= 3, $"position {i}: another community could have gone here"));
        }
    }
}
