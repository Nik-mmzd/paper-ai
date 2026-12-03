using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using PaperAi.Core.Paths;
using PaperAi.Plugins;

namespace PaperAi.Core.Issues;

/// <summary>What a template produces.</summary>
public enum TemplateFormat
{
    /// <summary>An HTML page; printable to PDF.</summary>
    Html,

    /// <summary>A Markdown document.</summary>
    Markdown,
}

/// <summary>A template folder with a valid manifest.</summary>
/// <param name="Id">Folder name; what settings refer to.</param>
/// <param name="Name">Display name.</param>
/// <param name="Format">Output format.</param>
/// <param name="Directory">Full path of the template folder.</param>
/// <param name="EntryFile">File name of the Scriban template inside <paramref name="Directory"/>.</param>
/// <param name="IsUserTemplate">The template comes from the user templates folder.</param>
public sealed record TemplateInfo(
    string Id,
    LocalizedText Name,
    TemplateFormat Format,
    string Directory,
    string EntryFile,
    bool IsUserTemplate)
{
    /// <summary>Full path of the entry file.</summary>
    public string EntryPath => Path.Combine(Directory, EntryFile);
}

/// <summary>The requested template is neither bundled nor among the user templates.</summary>
public sealed class TemplateNotFoundException(string templateId, string message) : KeyNotFoundException(message)
{
    /// <summary>The identifier that was looked up.</summary>
    public string TemplateId { get; } = templateId;
}

/// <summary>
/// Lists issue templates. Each template is a folder with a <c>template.json</c> manifest; bundled templates
/// live next to the executable, user templates in the data folder. A user template with the same folder name
/// replaces the bundled one. Broken templates are skipped and logged.
/// </summary>
public sealed class TemplateCatalog
{
    /// <summary>Manifest file name inside a template folder.</summary>
    public const string ManifestFileName = "template.json";

    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly IAppPaths _paths;
    private readonly ILogger<TemplateCatalog> _logger;

    /// <summary>Creates a catalog over the bundled and user template folders of <paramref name="paths"/>.</summary>
    public TemplateCatalog(IAppPaths paths, ILogger<TemplateCatalog> logger)
    {
        _paths = paths;
        _logger = logger;
    }

    /// <summary>Scans both folders and returns the usable templates ordered by identifier.</summary>
    /// <remarks>The folders are read on every call, so templates added while the application runs show up.</remarks>
    public IReadOnlyList<TemplateInfo> List()
    {
        var result = new Dictionary<string, TemplateInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in Scan(_paths.BundledTemplatesDirectory, isUser: false))
            result[t.Id] = t;
        foreach (var t in Scan(_paths.UserTemplatesDirectory, isUser: true))
        {
            if (result.ContainsKey(t.Id))
                _logger.LogDebug("User template {TemplateId} overrides the bundled one", t.Id);
            result[t.Id] = t;
        }

        return result.Values.OrderBy(t => t.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Returns the template with the identifier, or <c>null</c>.</summary>
    public TemplateInfo? Find(string templateId) =>
        List().FirstOrDefault(t => string.Equals(t.Id, templateId, StringComparison.OrdinalIgnoreCase));

    /// <summary>Returns the template with the identifier.</summary>
    /// <exception cref="TemplateNotFoundException">No usable template has this identifier.</exception>
    public TemplateInfo Get(string templateId) =>
        Find(templateId) ?? throw new TemplateNotFoundException(
            templateId,
            $"Issue template '{templateId}' was not found in '{_paths.BundledTemplatesDirectory}' or '{_paths.UserTemplatesDirectory}'.");

    private IEnumerable<TemplateInfo> Scan(string root, bool isUser)
    {
        string[] folders;
        try
        {
            if (!Directory.Exists(root))
                return [];
            folders = Directory.GetDirectories(root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(e, "Cannot read the templates folder {Folder}", root);
            return [];
        }

        var list = new List<TemplateInfo>();
        foreach (var folder in folders)
        {
            var info = TryLoad(folder, isUser);
            if (info is not null)
                list.Add(info);
        }

        return list;
    }

    private TemplateInfo? TryLoad(string folder, bool isUser)
    {
        var id = Path.GetFileName(folder);
        var manifestPath = Path.Combine(folder, ManifestFileName);
        try
        {
            if (!File.Exists(manifestPath))
            {
                // Folders without a manifest are not templates (for example, shared assets); not an error.
                _logger.LogDebug("Skipping {Folder}: no {Manifest}", folder, ManifestFileName);
                return null;
            }

            var manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(manifestPath), ManifestJsonOptions)
                           ?? throw new InvalidDataException("The manifest is empty.");

            var format = manifest.Format?.Trim().ToLowerInvariant() switch
            {
                "html" => TemplateFormat.Html,
                "markdown" or "md" => TemplateFormat.Markdown,
                _ => throw new InvalidDataException($"Unknown format '{manifest.Format}'; expected 'html' or 'markdown'."),
            };

            var entry = manifest.Entry?.Trim();
            if (string.IsNullOrEmpty(entry))
                entry = format == TemplateFormat.Html ? "template.html" : "template.md";
            if (entry != Path.GetFileName(entry) || entry is "." or "..")
                throw new InvalidDataException($"Entry '{entry}' must be a file name inside the template folder.");
            if (!File.Exists(Path.Combine(folder, entry)))
                throw new InvalidDataException($"Entry file '{entry}' is missing.");

            return new TemplateInfo(id, BuildName(manifest.Name, id), format, Path.GetFullPath(folder), entry, isUser);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            if (isUser)
                _logger.LogWarning("Skipping user template {TemplateId} in {Folder}: {Reason}", id, folder, e.Message);
            else
                _logger.LogError("Skipping bundled template {TemplateId} in {Folder}: {Reason}", id, folder, e.Message);
            return null;
        }
    }

    /// <summary>The name is either a plain string or an object keyed by language code.</summary>
    private static LocalizedText BuildName(JsonElement name, string id)
    {
        if (name.ValueKind == JsonValueKind.String)
            return string.IsNullOrWhiteSpace(name.GetString()) ? new LocalizedText(id) : new LocalizedText(name.GetString()!.Trim());
        if (name.ValueKind != JsonValueKind.Object)
            return new LocalizedText(id);

        var clean = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in name.EnumerateObject())
        {
            if (p.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.Name) && !string.IsNullOrWhiteSpace(p.Value.GetString()))
                clean[p.Name.Trim().ToLowerInvariant()] = p.Value.GetString()!.Trim();
        }

        if (clean.Count == 0)
            return new LocalizedText(id);

        var fallback = clean.TryGetValue("en", out var en) ? en : clean.Values.First();
        return new LocalizedText(fallback, clean);
    }

    private sealed class Manifest
    {
        [JsonPropertyName("name")]
        public JsonElement Name { get; set; }

        [JsonPropertyName("format")]
        public string? Format { get; set; }

        [JsonPropertyName("entry")]
        public string? Entry { get; set; }
    }
}
