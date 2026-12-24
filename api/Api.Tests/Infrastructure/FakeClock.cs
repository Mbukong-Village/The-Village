namespace Api.Tests.Infrastructure;

// A clock tests can set and move forward.
public sealed class FakeClock(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now = _now.Add(by);

    public void AdvanceMonths(int months) => _now = _now.AddMonths(months);
}
