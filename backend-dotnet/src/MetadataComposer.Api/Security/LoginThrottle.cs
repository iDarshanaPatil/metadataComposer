namespace MetadataComposer.Security;

/// <summary>In-memory, per-process limit of 10 login attempts per address per minute.</summary>
public sealed class LoginThrottle(TimeProvider time)
{
    private const int MaxAttempts = 10;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly Dictionary<string, Queue<long>> attempts = [];

    public bool TryRecordAttempt(string address)
    {
        lock (attempts)
        {
            var now = time.GetTimestamp();
            if (!attempts.TryGetValue(address, out var queue)) attempts[address] = queue = new Queue<long>();
            while (queue.Count > 0 && time.GetElapsedTime(queue.Peek(), now) > Window) queue.Dequeue();
            if (queue.Count >= MaxAttempts) return false;
            queue.Enqueue(now);
            return true;
        }
    }

    public void Reset(string address)
    {
        lock (attempts) attempts.Remove(address);
    }
}
