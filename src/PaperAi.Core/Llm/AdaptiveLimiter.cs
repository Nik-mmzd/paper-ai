namespace PaperAi.Core.Llm;

/// <summary>
/// Limits parallel model requests shared by all clients of a run. On rate limiting the limit is lowered,
/// down to one request at a time, and every request waits until the provider's pause is over, so that
/// queued requests do not keep hitting a provider that already said "wait".
/// </summary>
public sealed class AdaptiveLimiter
{
    private readonly SemaphoreSlim _semaphore;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private int _limit;
    private DateTimeOffset _resumeAt = DateTimeOffset.MinValue;

    public AdaptiveLimiter(int limit, TimeProvider? time = null)
    {
        _limit = Math.Max(1, limit);
        _semaphore = new SemaphoreSlim(_limit, _limit);
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Current number of allowed parallel requests.</summary>
    public int Limit
    {
        get
        {
            lock (_lock)
                return _limit;
        }
    }

    /// <summary>When the current pause ends; in the past when there is none. For tests.</summary>
    internal DateTimeOffset ResumeAt
    {
        get
        {
            lock (_lock)
                return _resumeAt;
        }
    }

    /// <summary>Waits for a slot and for the end of any pause; dispose the result to release the slot.</summary>
    public async Task<IDisposable> AcquireAsync(CancellationToken ct)
    {
        await _semaphore.WaitAsync(ct);
        try
        {
            while (true)
            {
                DateTimeOffset resumeAt;
                lock (_lock)
                    resumeAt = _resumeAt;
                var wait = resumeAt - _time.GetUtcNow();
                if (wait <= TimeSpan.Zero)
                    break;
                await Task.Delay(wait, _time, ct);
            }
        }
        catch
        {
            _semaphore.Release();
            throw;
        }

        return new Releaser(_semaphore);
    }

    /// <summary>Holds back all requests for <paramref name="wait"/> (or longer, if a longer pause is already set).</summary>
    public void PauseFor(TimeSpan wait)
    {
        var until = _time.GetUtcNow() + wait;
        lock (_lock)
        {
            if (until > _resumeAt)
                _resumeAt = until;
        }
    }

    /// <summary>Halves the limit (not below one). Returns <c>true</c> if it changed.</summary>
    public bool Reduce()
    {
        int remove;
        lock (_lock)
        {
            if (_limit <= 1)
                return false;
            var target = Math.Max(1, _limit / 2);
            remove = _limit - target;
            _limit = target;
        }

        // Permanently take the removed permits as soon as they are free.
        for (var i = 0; i < remove; i++)
            _ = _semaphore.WaitAsync();
        return true;
    }

    private sealed class Releaser(SemaphoreSlim semaphore) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
                semaphore.Release();
        }
    }
}
