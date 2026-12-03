namespace PaperAi.Core.Paths;

/// <summary>Where the application keeps its files.</summary>
public interface IAppPaths
{
    /// <summary>Folder with the executable and bundled templates and plugins.</summary>
    string AppDirectory { get; }

    /// <summary>Writable data folder: settings, database, logs, user plugins and templates.</summary>
    string DataDirectory { get; }

    /// <summary>Settings file.</summary>
    string SettingsFile { get; }

    /// <summary>SQLite database file.</summary>
    string DatabaseFile { get; }

    /// <summary>Log folder.</summary>
    string LogsDirectory { get; }

    /// <summary>Templates shipped with the application.</summary>
    string BundledTemplatesDirectory { get; }

    /// <summary>Templates added by the user.</summary>
    string UserTemplatesDirectory { get; }

    /// <summary>Plugins shipped with the application.</summary>
    string BundledPluginsDirectory { get; }

    /// <summary>Plugins added by the user.</summary>
    string UserPluginsDirectory { get; }

    /// <summary>Cache of rendered issues (HTML with template assets).</summary>
    string RenderDirectory { get; }

    /// <summary>Default folder for finished issues.</summary>
    string DefaultOutputDirectory { get; }
}
