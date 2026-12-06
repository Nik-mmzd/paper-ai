namespace PaperAi.Core.Paths;

/// <summary>
/// Portable layout: data lives in <c>data\</c> next to the executable; if that folder is not writable,
/// the per-user application data folder is used instead. Uses only cross-platform .NET APIs.
/// </summary>
public sealed class PortableAppPaths : IAppPaths
{
    /// <summary>Name of the data folder next to the executable.</summary>
    public const string DataFolderName = "data";

    /// <summary>Name of the fallback folder under the per-user application data folder.</summary>
    public const string FallbackFolderName = "PaperAi";

    /// <summary>Name of the default output folder under the user's documents.</summary>
    public const string OutputFolderName = "Paper AI";

    /// <summary>Creates paths with explicit folders.</summary>
    public PortableAppPaths(string appDirectory, string dataDirectory, string defaultOutputDirectory)
    {
        AppDirectory = Path.GetFullPath(appDirectory);
        DataDirectory = Path.GetFullPath(dataDirectory);
        DefaultOutputDirectory = Path.GetFullPath(defaultOutputDirectory);
    }

    /// <inheritdoc />
    public string AppDirectory { get; }
    /// <inheritdoc />
    public string DataDirectory { get; }
    /// <inheritdoc />
    public string DefaultOutputDirectory { get; }
    /// <inheritdoc />
    public string SettingsFile => Path.Combine(DataDirectory, "settings.json");
    /// <inheritdoc />
    public string DatabaseFile => Path.Combine(DataDirectory, "paperai.db");
    /// <inheritdoc />
    public string LogsDirectory => Path.Combine(DataDirectory, "logs");
    /// <inheritdoc />
    public string BundledTemplatesDirectory => Path.Combine(AppDirectory, "templates");
    /// <inheritdoc />
    public string UserTemplatesDirectory => Path.Combine(DataDirectory, "templates");
    /// <inheritdoc />
    public string BundledPluginsDirectory => Path.Combine(AppDirectory, "plugins");
    /// <inheritdoc />
    public string UserPluginsDirectory => Path.Combine(DataDirectory, "plugins");
    /// <inheritdoc />
    public string RenderDirectory => Path.Combine(DataDirectory, "render");

    /// <summary>
    /// Resolves the layout for an application installed in <paramref name="appDirectory"/>.
    /// </summary>
    /// <param name="appDirectory">Folder of the executable.</param>
    /// <param name="dataDirectoryOverride">Explicit data folder (developer tools and tests).</param>
    /// <param name="isWritable">Writability probe; defaults to creating and deleting a file.</param>
    public static PortableAppPaths Resolve(
        string appDirectory,
        string? dataDirectoryOverride = null,
        Func<string, bool>? isWritable = null)
    {
        isWritable ??= IsDirectoryWritable;

        string dataDirectory;
        if (!string.IsNullOrWhiteSpace(dataDirectoryOverride))
        {
            dataDirectory = dataDirectoryOverride;
        }
        else
        {
            // On Linux and macOS ~/.config may not exist yet; without DoNotVerify GetFolderPath then returns an empty
            // string, which would put the data into the current folder. EnsureCreated creates the folder.
            var appData = Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify);
            var portable = Path.Combine(appDirectory, DataFolderName);
            dataDirectory = isWritable(portable) ? portable : Path.Combine(appData, FallbackFolderName);
        }

        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrEmpty(documents))
            documents = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        return new PortableAppPaths(appDirectory, dataDirectory, Path.Combine(documents, OutputFolderName));
    }

    /// <summary>Creates the data folder and its subfolders.</summary>
    public void EnsureCreated()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(UserTemplatesDirectory);
        Directory.CreateDirectory(UserPluginsDirectory);
        Directory.CreateDirectory(RenderDirectory);
    }

    /// <summary>Checks that the folder exists or can be created, and that a file can be written into it.</summary>
    public static bool IsDirectoryWritable(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var probe = Path.Combine(directory, $".write-test-{Guid.NewGuid():N}");
            using (File.Create(probe, 1, FileOptions.DeleteOnClose))
            {
            }

            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
