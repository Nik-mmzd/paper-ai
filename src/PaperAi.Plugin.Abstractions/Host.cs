namespace PaperAi.Plugins;

/// <summary>Services the core provides to a plugin.</summary>
public interface IPluginHost
{
    /// <summary>A writable folder owned by the plugin.</summary>
    string DataDirectory { get; }

    /// <summary>Storage for secrets, scoped to the plugin (see <see cref="ISecretStore"/>).</summary>
    ISecretStore Secrets { get; }

    /// <summary>The application log.</summary>
    IPluginLogger Logger { get; }

    /// <summary>A shared HTTP client. Do not dispose it and do not change its default headers.</summary>
    HttpClient HttpClient { get; }

    /// <summary>The clock; use it instead of <see cref="DateTimeOffset.UtcNow"/> so that tests can control time.</summary>
    TimeProvider TimeProvider { get; }

    /// <summary>
    /// Current values of <see cref="IPlugin.PluginSettings"/>, without <see cref="SettingKind.Secret"/> fields:
    /// those are kept in the secret store and read with <c>Secrets.GetAsync(field key)</c>.
    /// </summary>
    SettingsValues GetPluginSettings();
}

/// <summary>
/// Key-value storage for secrets: encrypted for the user on Windows, a file only the user can read on Linux and macOS.
/// </summary>
public interface ISecretStore
{
    /// <summary>Returns the secret or <c>null</c> when it is not set.</summary>
    Task<string?> GetAsync(string name, CancellationToken ct);

    /// <summary>Stores the secret; <c>null</c> or empty removes it.</summary>
    Task SetAsync(string name, string? value, CancellationToken ct);
}

/// <summary>Log levels available to plugins.</summary>
public enum PluginLogLevel
{
    /// <summary>Diagnostic details.</summary>
    Debug,
    /// <summary>Normal progress.</summary>
    Information,
    /// <summary>Something went wrong but work continues.</summary>
    Warning,
    /// <summary>An operation failed.</summary>
    Error,
}

/// <summary>Writes to the application log. Never pass secrets in messages.</summary>
public interface IPluginLogger
{
    /// <summary>Writes a message.</summary>
    void Log(PluginLogLevel level, string message, Exception? exception = null);
}

/// <summary>Whether a plugin needs authorization.</summary>
public enum AuthStatus
{
    /// <summary>The plugin works without signing in.</summary>
    NotRequired,
    /// <summary>Signed in.</summary>
    Authorized,
    /// <summary>The user must sign in before fetching.</summary>
    Required,
}

/// <summary>Authorization state.</summary>
/// <param name="Status">Current status.</param>
/// <param name="Account">Display name of the signed-in account, if any.</param>
public sealed record AuthState(AuthStatus Status, string? Account = null)
{
    /// <summary>The plugin does not need authorization.</summary>
    public static AuthState NotRequired { get; } = new(AuthStatus.NotRequired);
}

/// <summary>Kinds of authorization steps.</summary>
public enum AuthStepKind
{
    /// <summary>Ask the user for a value and pass it to the next call.</summary>
    Input,
    /// <summary>Authorization finished successfully.</summary>
    Done,
    /// <summary>Authorization failed; the flow starts over with a <c>null</c> input.</summary>
    Failed,
}

/// <summary>One step of step-by-step authorization.</summary>
/// <param name="Kind">What the core should do next.</param>
/// <param name="Prompt">What to ask for <see cref="AuthStepKind.Input"/>.</param>
/// <param name="IsSecret">Mask the input (passwords, codes).</param>
/// <param name="Message">Error or status text for the user.</param>
public sealed record AuthStep(AuthStepKind Kind, LocalizedText? Prompt = null, bool IsSecret = false, LocalizedText? Message = null)
{
    /// <summary>Ask the user for a value.</summary>
    public static AuthStep Ask(LocalizedText prompt, bool isSecret = false) => new(AuthStepKind.Input, prompt, isSecret);

    /// <summary>Authorization finished.</summary>
    public static AuthStep Done() => new(AuthStepKind.Done);

    /// <summary>Authorization failed.</summary>
    public static AuthStep Fail(LocalizedText message) => new(AuthStepKind.Failed, Message: message);
}
