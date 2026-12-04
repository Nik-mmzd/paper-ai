using PaperAi.Core.Settings;

namespace PaperAi.UI;

/// <summary>
/// The edition the issues screen shows and "Collect now" collects; a new source goes into it unless it is added on the
/// page of another edition. One per window (per browser tab in the web mode); a new window opens on the edition chosen
/// last.
/// </summary>
/// <remarks>
/// <see cref="Changed"/> is raised on any thread; components re-render with <c>InvokeAsync</c>. The editions it gives
/// are a shared snapshot of the saved settings, for reading only: a screen that changes settings takes its own copy
/// from the settings store.
/// </remarks>
public sealed class EditionContext : IDisposable
{
    private readonly ISettingsStore _settings;
    private readonly EditionSelection _last;
    private readonly Lock _lock = new();
    private AppSettings _snapshot;
    private string _id;

    /// <summary>Creates the context on the edition chosen last, or the first one.</summary>
    public EditionContext(ISettingsStore settings, EditionSelection last)
    {
        _settings = settings;
        _last = last;
        _snapshot = settings.Get();
        _id = _snapshot.EditionOrFirst(last.LastId).Id;
        _settings.Changed += OnSettingsChanged;
    }

    /// <summary>Raised when another edition is chosen, or the editions were changed (saved, added, renamed, deleted).</summary>
    public event Action? Changed;

    /// <summary>Id of the current edition; it always exists.</summary>
    public string Id
    {
        get
        {
            lock (_lock)
                return _id;
        }
    }

    /// <summary>The current edition as saved.</summary>
    public Edition Current
    {
        get
        {
            lock (_lock)
                return _snapshot.EditionOrFirst(_id);
        }
    }

    /// <summary>All editions, in their order.</summary>
    public IReadOnlyList<Edition> All
    {
        get
        {
            lock (_lock)
                return _snapshot.Editions;
        }
    }

    /// <summary>Whether there is more than one edition; with one, the interface does not mention editions.</summary>
    public bool HasSeveral => All.Count > 1;

    /// <summary>Makes the edition current; an unknown id is ignored.</summary>
    public void Select(string id)
    {
        lock (_lock)
        {
            if (_id == id || _snapshot.FindEdition(id) is null)
                return;
            _id = id;
        }

        _last.LastId = id;
        Changed?.Invoke();
    }

    /// <inheritdoc />
    public void Dispose() => _settings.Changed -= OnSettingsChanged;

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        // A deleted current edition gives way to the first one; the choice and the snapshot change together.
        lock (_lock)
        {
            _snapshot = _settings.Get();
            _id = _snapshot.EditionOrFirst(_id).Id;
        }

        Changed?.Invoke();
    }
}

/// <summary>The edition chosen last in any window, for the next window to open on. Kept while the program runs.</summary>
public sealed class EditionSelection
{
    private volatile string? _lastId;

    /// <summary>Id of the edition chosen last; <c>null</c> before any choice.</summary>
    public string? LastId
    {
        get => _lastId;
        set => _lastId = value;
    }
}
