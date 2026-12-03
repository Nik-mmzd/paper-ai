using System.Runtime.Loader;
using Microsoft.Extensions.Logging.Abstractions;
using PaperAi.Core.Sources;
using PaperAi.Plugins;

namespace PaperAi.Sources.Telegram.Tests;

/// <summary>The core loads the real Telegram plugin from a folder, as the application does.</summary>
public sealed class PluginLoaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "paperai-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Loaded assemblies stay locked until the test process ends.
        }
    }

    private string Folder(string name, params string[] files)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        foreach (var file in files)
            File.Copy(Path.Combine(AppContext.BaseDirectory, file), Path.Combine(folder, file));
        return folder;
    }

    [Fact]
    public void Loads_the_plugin_into_its_own_context_with_the_shared_contract()
    {
        Folder("Telegram", "PaperAi.Sources.Telegram.dll", "WTelegramClient.dll", "plugin.json");

        var (plugins, problems) = PluginLoader.Load([(_root, PluginOrigin.Bundled)], NullLogger.Instance);

        Assert.Empty(problems);
        var entry = Assert.Single(plugins);
        Assert.Equal(("telegram", PluginOrigin.Bundled), (entry.Plugin.Info.Id, entry.Origin));
        Assert.NotSame(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(entry.Plugin.GetType().Assembly));
        Assert.Same(typeof(ISourcePlugin).Assembly, entry.Plugin.GetType().GetInterface(nameof(ISourcePlugin))!.Assembly);
    }

    [Fact]
    public void Broken_folders_are_reported()
    {
        Folder("Empty");
        Folder("NoPlugin", "WTelegramClient.dll");
        File.Move(Path.Combine(_root, "NoPlugin", "WTelegramClient.dll"), Path.Combine(_root, "NoPlugin", "NoPlugin.dll"));
        var badManifest = Folder("BadManifest");
        File.WriteAllText(Path.Combine(badManifest, PluginLoader.ManifestFile), """{ "assembly": "..\\evil.dll" }""");

        var (plugins, problems) = PluginLoader.Load([(_root, PluginOrigin.User), (Path.Combine(_root, "missing"), PluginOrigin.User)], NullLogger.Instance);

        Assert.Empty(plugins);
        Assert.Equal(["BadManifest", "Empty", "NoPlugin"], problems.Select(p => Path.GetFileName(p.Folder)));
        Assert.Contains("contains no plugin", problems[2].Message, StringComparison.Ordinal);
    }
}
