namespace PaperAi.Web.Platform;

/// <summary>
/// One running copy per data folder: an exclusive lock on <c>paperai.lock</c> in the data folder, released by the
/// system when the process ends, even after a crash. The copy with the interface also writes its address to
/// <c>web-address.txt</c>, so that starting the program again opens the browser on the running copy.
/// </summary>
internal sealed class InstanceLock : IDisposable
{
    /// <summary>Name of the lock file in the data folder.</summary>
    public const string LockFileName = "paperai.lock";

    /// <summary>Name of the file with the address of the running interface.</summary>
    public const string AddressFileName = "web-address.txt";

    private readonly FileStream _lock;
    private readonly string _addressFile;

    private InstanceLock(FileStream lockStream, string dataDirectory)
    {
        _lock = lockStream;
        _addressFile = Path.Combine(dataDirectory, AddressFileName);
    }

    /// <summary>Takes the lock of the data folder, or returns <c>null</c> when another copy holds it.</summary>
    public static InstanceLock? TryAcquire(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        try
        {
            // FileShare.None is an exclusive lock on Windows and an flock() on Linux and macOS.
            var stream = new FileStream(Path.Combine(dataDirectory, LockFileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var instance = new InstanceLock(stream, dataDirectory);
            // Left by a copy that did not exit cleanly: nobody serves that address now.
            instance.DeleteAddress();
            return instance;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>The address written by the running copy, if it has an interface.</summary>
    public static string? ReadAddress(string dataDirectory)
    {
        try
        {
            var text = File.ReadAllText(Path.Combine(dataDirectory, AddressFileName)).Trim();
            return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp ? uri.AbsoluteUri : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Tells later starts where the interface of this copy is.</summary>
    public void PublishAddress(string address) => File.WriteAllText(_addressFile, address);

    /// <inheritdoc />
    public void Dispose()
    {
        DeleteAddress();
        _lock.Dispose();
    }

    private void DeleteAddress()
    {
        try
        {
            File.Delete(_addressFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The next copy that takes the lock tries again.
        }
    }
}
