using Microsoft.Extensions.Logging;
using PaperAi.Core.Storage;

namespace PaperAi.Core.Settings;

/// <summary>Creating, copying, renaming and deleting editions: their settings and what the database keeps for them.</summary>
public sealed class EditionService(ISettingsStore settings, EditionRepository storage, Pipeline.RunService runs, ILogger<EditionService> logger)
{
    /// <summary>Whether the name is free: no other edition has it, ignoring case and extra spaces.</summary>
    public bool IsNameFree(string name, string? exceptId = null)
    {
        var wanted = CleanName(name);
        return settings.Get().Editions.All(e => e.Id == exceptId || !string.Equals(e.Name, wanted, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>Creates an edition with the defaults of the issue language. It reads no sources yet.</summary>
    public async Task<Edition> CreateAsync(string name, string issueLanguage, CancellationToken ct)
    {
        var edition = Edition.CreateDefault(Edition.NewId(), CleanName(name), issueLanguage);
        var saved = await AddAsync(edition, ct);
        logger.LogInformation("Edition {Edition} ({EditionId}) created", saved.Name, saved.Id);
        return saved;
    }

    /// <summary>
    /// Copies an edition: its settings and its sources, but not its issues. The copy does not run by the schedule
    /// until the user turns it on, so that two editions do not start collecting and printing at once by surprise.
    /// </summary>
    public async Task<Edition> CopyAsync(string editionId, string name, CancellationToken ct)
    {
        var original = settings.Get().FindEdition(editionId) ?? throw new KeyNotFoundException($"The edition '{editionId}' does not exist.");
        var copy = original.Copy(Edition.NewId(), CleanName(name));
        copy.Schedule.Enabled = false;
        var saved = await AddAsync(copy, ct);
        await storage.CopySourcesAsync(original.Id, saved.Id, ct);
        logger.LogInformation("Edition {Edition} ({EditionId}) copied from {Original}", saved.Name, saved.Id, original.Name);
        return saved;
    }

    /// <summary>Renames an edition.</summary>
    public async Task RenameAsync(string editionId, string name, CancellationToken ct)
    {
        var s = settings.Get();
        var edition = s.FindEdition(editionId) ?? throw new KeyNotFoundException($"The edition '{editionId}' does not exist.");
        edition.Name = CleanName(name);
        await settings.SaveAsync(s, ct);
    }

    /// <summary>
    /// Deletes an edition with its issues. Files saved on disk and the sources stay. The last edition and an edition being
    /// collected cannot be deleted.
    /// </summary>
    public async Task DeleteAsync(string editionId, CancellationToken ct)
    {
        var s = settings.Get();
        var edition = s.FindEdition(editionId) ?? throw new KeyNotFoundException($"The edition '{editionId}' does not exist.");
        if (s.Editions.Count == 1)
            throw new InvalidOperationException("The last edition cannot be deleted.");
        if (runs.RunningEditionId == editionId)
            throw new InvalidOperationException("The edition is being collected now.");

        // Settings first: if the database step fails, what is left there belongs to no edition and is never shown.
        s.Editions.Remove(edition);
        await settings.SaveAsync(s, ct);
        await storage.DeleteAsync(editionId, ct);
        logger.LogInformation("Edition {Edition} ({EditionId}) deleted with its issues", edition.Name, edition.Id);
    }

    private async Task<Edition> AddAsync(Edition edition, CancellationToken ct)
    {
        var s = settings.Get();
        s.Editions.Add(edition);
        await settings.SaveAsync(s, ct);
        return settings.Get().FindEdition(edition.Id)!;
    }

    /// <summary>The name as it is saved: trimmed, with runs of spaces made single.</summary>
    public static string CleanName(string name) =>
        string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
