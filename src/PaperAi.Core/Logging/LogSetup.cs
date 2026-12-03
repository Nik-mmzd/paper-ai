using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Extensions.Logging;

namespace PaperAi.Core.Logging;

/// <summary>Configures the application log: a daily rolling file in the logs folder.</summary>
public static class LogSetup
{
    /// <summary>Message template for log files.</summary>
    public const string FileTemplate = "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}";

    /// <summary>
    /// Creates a logger factory writing to <paramref name="logsDirectory"/>. Dispose the result to flush the file.
    /// </summary>
    /// <param name="logsDirectory">Folder for log files.</param>
    /// <param name="minimumLevel">Lowest level written to the file.</param>
    /// <param name="configure">Extra sinks, for example the console for developer tools.</param>
    public static ILoggerFactory CreateLoggerFactory(
        string logsDirectory,
        LogEventLevel minimumLevel = LogEventLevel.Information,
        Action<LoggerConfiguration>? configure = null)
    {
        Directory.CreateDirectory(logsDirectory);
        var config = new LoggerConfiguration()
            .MinimumLevel.Is(minimumLevel)
            .MinimumLevel.Override("System.Net.Http", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.File(
                Path.Combine(logsDirectory, "paperai-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                outputTemplate: FileTemplate,
                shared: true);
        configure?.Invoke(config);

        Logger logger = config.CreateLogger();
        return new SerilogLoggerFactory(logger, dispose: true);
    }
}
