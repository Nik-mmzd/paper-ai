using Microsoft.Extensions.Logging;
using PaperAi.Core.Logging;
using PaperAi.Core.Paths;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;

namespace PaperAi.Cli;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        string? dataDir = null;
        var rest = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--data" && i + 1 < args.Length)
                dataDir = args[++i];
            else
                rest.Add(args[i]);
        }

        var paths = PortableAppPaths.Resolve(AppContext.BaseDirectory, dataDir);
        paths.EnsureCreated();
        using var loggerFactory = LogSetup.CreateLoggerFactory(paths.LogsDirectory);

        var command = rest.Count > 0 ? rest[0] : "info";
        switch (command)
        {
            case "info":
            {
                var settings = new JsonSettingsStore(paths.SettingsFile, loggerFactory.CreateLogger<JsonSettingsStore>());
                var db = new Database(paths.DatabaseFile, loggerFactory.CreateLogger<Database>());
                await db.MigrateAsync(CancellationToken.None);
                var s = settings.Get();
                Console.WriteLine($"App folder:      {paths.AppDirectory}");
                Console.WriteLine($"Data folder:     {paths.DataDirectory}");
                Console.WriteLine($"Settings:        {paths.SettingsFile}");
                Console.WriteLine($"Database:        {paths.DatabaseFile} (schema {Database.LatestVersion})");
                Console.WriteLine($"Logs:            {paths.LogsDirectory}");
                Console.WriteLine($"Output folder:   {paths.DefaultOutputDirectory}");
                Console.WriteLine($"Issue language:  {s.Model.IssueLanguage}");
                return 0;
            }
            default:
                Console.Error.WriteLine($"Unknown command '{command}'.");
                return 2;
        }
    }
}
