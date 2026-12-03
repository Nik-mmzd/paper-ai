using System.Reflection;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace PaperAi.Core.Storage;

/// <summary>Opens connections to the SQLite database and applies migrations.</summary>
public sealed partial class Database
{
    private const string MigrationPrefix = "PaperAi.Core.Storage.Migrations.";
    private readonly string _connectionString;
    private readonly ILogger<Database> _logger;

    /// <summary>Creates a database bound to <paramref name="path"/>. Nothing is opened yet.</summary>
    public Database(string path, ILogger<Database> logger)
    {
        Path = path;
        _logger = logger;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = true,
            Pooling = true,
            DefaultTimeout = 30,
        }.ToString();
    }

    /// <summary>Database file.</summary>
    public string Path { get; }

    /// <summary>Opens a new connection; dispose it after use.</summary>
    public async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);
        await connection.ExecuteAsync("PRAGMA busy_timeout = 10000;");
        return connection;
    }

    /// <summary>Brings the schema to the latest version. Safe to call on every start.</summary>
    public async Task MigrateAsync(CancellationToken ct)
    {
        var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        await using var connection = await OpenAsync(ct);
        await connection.ExecuteAsync("PRAGMA journal_mode = WAL;");
        var current = await connection.ExecuteScalarAsync<long>("PRAGMA user_version;");

        foreach (var (version, name) in GetMigrations().Where(m => m.Version > current))
        {
            ct.ThrowIfCancellationRequested();
            var sql = ReadResource(name);
            await using var tx = await connection.BeginTransactionAsync(ct);
            await connection.ExecuteAsync(sql, transaction: tx);
            await connection.ExecuteAsync($"PRAGMA user_version = {version};", transaction: tx);
            await tx.CommitAsync(ct);
            _logger.LogInformation("Applied database migration {Version} ({Name})", version, name[MigrationPrefix.Length..]);
        }
    }

    /// <summary>Latest schema version known to this build.</summary>
    public static int LatestVersion => GetMigrations().Max(m => m.Version);

    internal static IReadOnlyList<(int Version, string Name)> GetMigrations()
    {
        var list = new List<(int, string)>();
        foreach (var name in typeof(Database).Assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith(MigrationPrefix, StringComparison.Ordinal))
                continue;
            var match = MigrationName().Match(name[MigrationPrefix.Length..]);
            if (!match.Success)
                throw new InvalidOperationException($"Migration resource '{name}' must be named NNNN_description.sql.");
            list.Add((int.Parse(match.Groups[1].Value), name));
        }

        list.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        for (var i = 1; i < list.Count; i++)
        {
            if (list[i].Item1 == list[i - 1].Item1)
                throw new InvalidOperationException($"Duplicate migration number {list[i].Item1}.");
        }

        return list;
    }

    private static string ReadResource(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
                           ?? throw new InvalidOperationException($"Missing resource {name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [GeneratedRegex(@"^(\d{4})_[\w-]+\.sql$")]
    private static partial Regex MigrationName();
}
