using System.Globalization;
using System.Net;
using System.Text.Json;

namespace PaperAi.Core.Updates;

/// <summary>Where the project is published.</summary>
public static class ProjectLinks
{
    /// <summary>GitHub repository of the application, <c>owner/name</c>.</summary>
    public const string Repository = "Nik-mmzd/paper-ai";

    /// <summary>Project page.</summary>
    public const string HomePage = "https://github.com/" + Repository;

    /// <summary>Page with all releases.</summary>
    public const string ReleasesPage = HomePage + "/releases";
}

/// <summary>The latest stable release of a repository.</summary>
/// <param name="Version">Version from the release tag, without a leading <c>v</c>.</param>
/// <param name="Url">Page of the release.</param>
public sealed record ReleaseInfo(string Version, string Url);

/// <summary>Tells the latest release of a repository.</summary>
public interface IReleaseSource
{
    /// <summary>Returns the latest stable release, or <c>null</c> when the repository has none yet.</summary>
    Task<ReleaseInfo?> GetLatestAsync(string repository, CancellationToken ct);
}

/// <summary>
/// GitHub releases: one anonymous request to <c>/repos/{owner}/{name}/releases/latest</c>, which skips drafts and
/// pre-releases. Nothing about the user is sent.
/// </summary>
public sealed class GitHubReleaseSource(HttpClient http) : IReleaseSource
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <inheritdoc />
    public async Task<ReleaseInfo?> GetLatestAsync(string repository, CancellationToken ct)
    {
        if (!IsRepository(repository))
            throw new ArgumentException($"Not a GitHub repository name: {repository}", nameof(repository));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repository}/releases/latest");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        using var response = await http.SendAsync(request, timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
        var root = doc.RootElement;
        if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True
            || root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True)
            return null;
        var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
        var url = root.TryGetProperty("html_url", out var u) ? u.GetString() : null;
        if (string.IsNullOrWhiteSpace(tag))
            return null;
        return new ReleaseInfo(VersionText.StripPrefix(tag), url ?? $"https://github.com/{repository}/releases");
    }

    /// <summary>Whether the text is a GitHub <c>owner/name</c>: letters, digits and hyphens, plus <c>_</c> and <c>.</c> in the name.</summary>
    public static bool IsRepository(string? repository) =>
        repository is not null
        && repository.Split('/') is [var owner, var name]
        && owner.Length > 0 && owner.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
        && name.Length > 0 && name.Trim('.').Length > 0
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
}

/// <summary>Version numbers as release tags and plugins write them.</summary>
public static class VersionText
{
    /// <summary>Removes a leading <c>v</c> and surrounding spaces.</summary>
    public static string StripPrefix(string tag)
    {
        var text = tag.Trim();
        return text.Length > 1 && (text[0] == 'v' || text[0] == 'V') && char.IsAsciiDigit(text[1]) ? text[1..] : text;
    }

    /// <summary>
    /// Reads <c>1.2</c>, <c>v1.2.3</c> or <c>1.2.3.4</c>; build metadata after <c>+</c> is ignored. A pre-release
    /// (<c>1.2.0-beta</c>) or anything else does not parse.
    /// </summary>
    public static bool TryParse(string? text, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var core = StripPrefix(text);
        var plus = core.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0)
            core = core[..plus];
        if (core.Contains('-', StringComparison.Ordinal))
            return false;
        var parts = core.Split('.');
        if (parts.Length is < 1 or > 4)
            return false;
        var numbers = new int[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
                return false;
        }

        version = new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
        return true;
    }

    /// <summary>Whether <paramref name="latest"/> is a stable version newer than <paramref name="current"/>.</summary>
    public static bool IsNewer(string latest, string current) =>
        TryParse(latest, out var l) && TryParse(current, out var c) && l > c;

    /// <summary>The version of the running application, three parts.</summary>
    public static string Application { get; } =
        typeof(VersionText).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";
}
