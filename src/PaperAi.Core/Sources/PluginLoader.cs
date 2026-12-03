using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PaperAi.Plugins;

namespace PaperAi.Core.Sources;

/// <summary>Where a plugin comes from.</summary>
public enum PluginOrigin
{
    /// <summary>Compiled into the application.</summary>
    BuiltIn,

    /// <summary>A folder in <c>plugins\</c> next to the program, shipped with it.</summary>
    Bundled,

    /// <summary>A folder in the data folder's <c>plugins\</c>, added by the user: third-party code.</summary>
    User,
}

/// <summary>A plugin known to the catalog.</summary>
/// <param name="Plugin">The plugin.</param>
/// <param name="Origin">Where it comes from.</param>
/// <param name="Folder">Its folder; <c>null</c> for built-in plugins.</param>
public sealed record PluginEntry(IPlugin Plugin, PluginOrigin Origin, string? Folder);

/// <summary>A plugin folder that could not be used.</summary>
/// <param name="Folder">The folder.</param>
/// <param name="Message">What went wrong.</param>
public sealed record PluginProblem(string Folder, string Message);

/// <summary>
/// Loads plugins from folders. Each plugin lives in <c>plugins\&lt;name&gt;\</c> with its dependencies and is
/// loaded into its own <see cref="AssemblyLoadContext"/>; only the contract assembly is shared with the core. The
/// main assembly is named in <c>plugin.json</c> (<c>{"assembly": "My.Plugin.dll"}</c>) or is <c>&lt;name&gt;.dll</c>.
/// Every public non-abstract <see cref="IPlugin"/> (source, article or presentation plugin) with a parameterless
/// constructor is created.
/// </summary>
public static class PluginLoader
{
    /// <summary>Name of the optional manifest in a plugin folder.</summary>
    public const string ManifestFile = "plugin.json";

    /// <summary>Loads every plugin folder under the roots, in order. Broken folders are reported, not thrown.</summary>
    public static (List<PluginEntry> Plugins, List<PluginProblem> Problems) Load(
        IEnumerable<(string Root, PluginOrigin Origin)> roots, ILogger logger)
    {
        var plugins = new List<PluginEntry>();
        var problems = new List<PluginProblem>();
        foreach (var (root, origin) in roots)
        {
            if (!Directory.Exists(root))
                continue;
            foreach (var folder in Directory.EnumerateDirectories(root).Order(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var created = LoadFolder(folder);
                    if (created.Count == 0)
                        throw new InvalidOperationException("The assembly contains no plugin.");
                    foreach (var plugin in created)
                    {
                        plugins.Add(new PluginEntry(plugin, origin, folder));
                        logger.LogInformation("Loaded plugin {PluginId} {Version} from {Folder}", plugin.Info.Id, plugin.Info.Version, folder);
                    }
                }
                catch (Exception e)
                {
                    var message = e is TargetInvocationException { InnerException: { } inner } ? inner.Message : e.Message;
                    logger.LogError(e, "Plugin folder {Folder} could not be loaded", folder);
                    problems.Add(new PluginProblem(folder, message));
                }
            }
        }

        return (plugins, problems);
    }

    /// <summary>The main assembly of a plugin folder.</summary>
    internal static string FindMainAssembly(string folder)
    {
        var manifest = Path.Combine(folder, ManifestFile);
        string? name = null;
        if (File.Exists(manifest))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(manifest), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            name = doc.RootElement.TryGetProperty("assembly", out var value) ? value.GetString() : null;
            if (string.IsNullOrWhiteSpace(name) || Path.GetFileName(name) != name)
                throw new InvalidOperationException($"{ManifestFile} must name the plugin assembly file in \"assembly\".");
        }

        var path = Path.Combine(folder, name ?? Path.GetFileName(folder) + ".dll");
        return File.Exists(path)
            ? path
            : throw new FileNotFoundException($"The plugin assembly {Path.GetFileName(path)} is missing; name it in {ManifestFile}.", path);
    }

    private static List<IPlugin> LoadFolder(string folder)
    {
        var main = FindMainAssembly(folder);
        var context = new PluginLoadContext(main);
        var assembly = context.LoadFromAssemblyPath(main);
        return assembly.GetExportedTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IPlugin).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
            .Select(t => (IPlugin)Activator.CreateInstance(t)!)
            .ToList();
    }

    /// <summary>Resolves a plugin's own dependencies from its folder; the contract and the framework come from the core.</summary>
    private sealed class PluginLoadContext(string mainAssembly)
        : AssemblyLoadContext("plugin:" + Path.GetFileName(Path.GetDirectoryName(mainAssembly)), isCollectible: false)
    {
        private static readonly string ContractName = typeof(ISourcePlugin).Assembly.GetName().Name!;
        private readonly AssemblyDependencyResolver _resolver = new(mainAssembly);

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name == ContractName)
                return null;
            var path = _resolver.ResolveAssemblyToPath(assemblyName);
            return path is null ? null : LoadFromAssemblyPath(path);
        }

        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
        {
            var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
            return path is null ? IntPtr.Zero : LoadUnmanagedDllFromPath(path);
        }
    }
}
