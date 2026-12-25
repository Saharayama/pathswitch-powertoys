namespace PathSwitch.Core;

// PowerToys runs searches asynchronously. Refuse actions belonging to any
// older generation that has already been superseded at the plugin boundary.
// The host may retain an old result before the next query reaches the plugin;
// no plugin-only guard can detect a keystroke it has not received.
public sealed class QueryGuard
{
    private readonly object sync = new();
    private long highestGeneration = long.MinValue;
    private long revision;

    public long? Begin(long generation)
    {
        lock (sync)
        {
            if (generation < highestGeneration) return null;
            highestGeneration = generation;
            return ++revision;
        }
    }

    public bool IsCurrent(long ticket)
    {
        lock (sync) return ticket != 0 && ticket == revision;
    }

    public void Invalidate(Action update)
    {
        lock (sync)
        {
            update();
            revision++;
        }
    }

    public CommitStatus Commit(long ticket, Func<CommitStatus> action)
    {
        lock (sync)
        {
            if (ticket == 0 || ticket != revision) return CommitStatus.QueryChanged;
            var status = action();
            if (status == CommitStatus.Success) revision++;
            return status;
        }
    }
}
