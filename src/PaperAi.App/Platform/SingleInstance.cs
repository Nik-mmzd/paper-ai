using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace PaperAi.App.Platform;

/// <summary>
/// One running copy per data folder. The window instance also listens for a "show the window" signal, so starting
/// the program again brings the running window up instead of opening a second one. Copies with different data
/// folders (portable copies, <c>--data</c>) do not interfere.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _name;
    private EventWaitHandle? _showSignal;
    private RegisteredWaitHandle? _wait;

    private SingleInstance(Mutex mutex, string name)
    {
        _mutex = mutex;
        _name = name;
    }

    /// <summary>Takes the instance lock for the data folder, or returns <c>null</c> when another copy holds it.</summary>
    public static SingleInstance? TryAcquire(string dataDirectory)
    {
        var name = BaseName(dataDirectory);
        var mutex = new Mutex(initiallyOwned: true, name + ".instance", out var createdNew);
        if (!createdNew)
        {
            try
            {
                if (!mutex.WaitOne(0))
                {
                    mutex.Dispose();
                    return null;
                }
            }
            catch (AbandonedMutexException)
            {
                // The previous owner crashed; the lock is ours now.
            }
        }

        return new SingleInstance(mutex, name);
    }

    /// <summary>
    /// Asks the running window instance of the data folder to show its window. Returns <c>false</c> when the
    /// running copy has no window (a <c>--run</c> pass).
    /// </summary>
    public static bool SignalRunningWindow(string dataDirectory)
    {
        if (!EventWaitHandle.TryOpenExisting(BaseName(dataDirectory) + ".show", out var signal))
            return false;
        using (signal)
            return signal.Set();
    }

    /// <summary>Calls <paramref name="onShow"/> (on a pool thread) whenever another start asks for the window.</summary>
    public void ListenForShowRequests(Action onShow)
    {
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, _name + ".show");
        _wait = ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => onShow(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>Releases the lock. Call on the thread that acquired it.</summary>
    public void Dispose()
    {
        _wait?.Unregister(null);
        _showSignal?.Dispose();
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Not owned by this thread; closing the handle releases it anyway.
        }

        _mutex.Dispose();
    }

    private static string BaseName(string dataDirectory)
    {
        var key = Path.GetFullPath(dataDirectory).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];
        return $@"Local\PaperAi.{hash}";
    }
}
