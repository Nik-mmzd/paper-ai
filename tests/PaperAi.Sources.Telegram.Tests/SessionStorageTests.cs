using System.Collections.Concurrent;
using PaperAi.Plugins;

namespace PaperAi.Sources.Telegram.Tests;

public class SessionStorageTests
{
    [Fact]
    public async Task Saving_on_the_interface_thread_does_not_hang()
    {
        // The library calls Save synchronously, possibly on the interface thread. A store whose write resumes on
        // the captured context used to deadlock there and freeze the whole window.
        var secrets = new ContextBoundSecrets();
        var storage = await SessionStorage.LoadAsync(secrets, "session", TestContext.Current.CancellationToken);
        using var ui = new SingleThreadContext();

        var saved = ui.Run(() => storage.Save([1, 2, 3]));

        var finished = await Task.WhenAny(saved, Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.True(finished == saved, "Save hung on a single-threaded context");
        Assert.Equal(Convert.ToBase64String([1, 2, 3]), secrets.Value);
        Assert.Equal([1, 2, 3], storage.Data);
    }

    /// <summary>A secret store that, like a real one, resumes on the caller's context after awaiting.</summary>
    private sealed class ContextBoundSecrets : ISecretStore
    {
        public string? Value { get; private set; }

        public Task<string?> GetAsync(string name, CancellationToken ct) => Task.FromResult(Value);

        public async Task SetAsync(string name, string? value, CancellationToken ct)
        {
            await Task.Yield();
            Value = value;
        }
    }

    /// <summary>One thread that runs posted work, like a window's dispatcher.</summary>
    private sealed class SingleThreadContext : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];
        private readonly Thread _thread;

        public SingleThreadContext()
        {
            _thread = new Thread(() =>
            {
                SetSynchronizationContext(this);
                foreach (var (callback, state) in _queue.GetConsumingEnumerable())
                    callback(state);
            }) { IsBackground = true };
            _thread.Start();
        }

        public Task Run(Action action)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(_ =>
            {
                action();
                done.SetResult();
            }, null);
            return done.Task;
        }

        public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

        public void Dispose() => _queue.CompleteAdding();
    }
}
