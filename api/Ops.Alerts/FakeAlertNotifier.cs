using System.Collections.Concurrent;

namespace Ops.Alerts;

// For tests and for running without ntfy: keeps what was sent, in memory. FailNext makes the next send
// throw, as an unreachable ntfy server would.
public class FakeAlertNotifier : IAlertNotifier
{
    private readonly ConcurrentQueue<AlertMessage> _sent = new();
    private int _failNext;

    public IReadOnlyList<AlertMessage> Sent => [.. _sent];

    public void FailNext(int times = 1) => Interlocked.Exchange(ref _failNext, times);

    public void Clear() => _sent.Clear();

    public Task SendAsync(AlertMessage message, CancellationToken ct = default)
    {
        if (Interlocked.Decrement(ref _failNext) >= 0) throw new AlertSendFailedException("Fake: failing as asked.");
        Interlocked.Exchange(ref _failNext, 0);
        _sent.Enqueue(message);
        return Task.CompletedTask;
    }
}
