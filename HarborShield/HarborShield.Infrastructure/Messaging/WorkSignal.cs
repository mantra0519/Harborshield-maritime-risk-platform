using System.Collections.Concurrent;

namespace HarborShield.Infrastructure.Messaging;

public sealed class WorkSignal
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new();

    public void Notify(string channel)
    {
        var gate = Gate(channel);
        lock (gate)
        {
            if (gate.CurrentCount == 0)
                gate.Release();
        }
    }

    public async Task WaitAsync(string channel, TimeSpan timeout, CancellationToken cancellationToken)
    {
        await Gate(channel).WaitAsync(timeout, cancellationToken);
    }

    private SemaphoreSlim Gate(string channel) => _gates.GetOrAdd(channel, _ => new SemaphoreSlim(0, 1));
}
