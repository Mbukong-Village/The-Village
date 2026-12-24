using Api.Tests.Infrastructure;
using Api.Videos;

namespace Api.Tests;

// The fake provider's callbacks: Bunny's format and signature, with a key made for each run.
public class FakeVideoProviderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ItsSignedCallbacks_ReadBack_AndAnotherRunsDont()
    {
        var fake = new FakeVideoProvider(new FakeClock(Now));
        var (body, headers) = fake.SignedCallback("vid-1", status: 3, eventId: "e1");
        var read = fake.ReadCallback(n => headers.TryGetValue(n, out var v) ? v : null, body);
        Assert.Equal(new CallbackRead(CallbackCheck.Valid, new ProviderCallback("vid-1", CallbackEvent.Finished, "e1", Now)), read);

        var other = new FakeVideoProvider(new FakeClock(Now));
        Assert.Equal(CallbackCheck.BadSignature, other.ReadCallback(n => headers.TryGetValue(n, out var v) ? v : null, body).Check);
    }
}
