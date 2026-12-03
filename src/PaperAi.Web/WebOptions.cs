using System.Globalization;

namespace PaperAi.Web;

/// <summary>Command line of the web mode.</summary>
/// <param name="DataDirectory">Explicit data folder (<c>--data</c>).</param>
/// <param name="Port">Port of the built-in server (<c>--port</c>).</param>
/// <param name="RunOnce">Perform one pass and exit (<c>--run</c>).</param>
/// <param name="OpenBrowser">Open the interface in the browser after start (off with <c>--no-browser</c>).</param>
/// <param name="ShowHelp">Print the usage and exit (<c>--help</c>).</param>
internal sealed record WebOptions(string? DataDirectory, int Port, bool RunOnce, bool OpenBrowser, bool ShowHelp)
{
    /// <summary>With <c>--run</c>: the edition to collect, by name or id (<c>--edition</c>); <c>null</c> — all of them.</summary>
    public string? Edition { get; init; }

    /// <summary>The port when none is given; another one is taken when it is busy.</summary>
    public const int DefaultPort = 7317;

    /// <summary>Usage, printed by <c>--help</c> and after a mistake.</summary>
    public const string Usage = """
        Usage: PaperAi [--data <folder>] [--port <number>] [--no-browser] [--run [--edition <name>]]

          --data <folder>     data folder (default: "data" next to the program)
          --port <number>     port of the interface on this computer (default: 7317)
          --no-browser        do not open the browser after start
          --run               collect an issue of every edition, one after another, and exit
          --edition <name>    with --run: collect only this edition
          --help              show this text

        Exit codes of --run (the worst of the editions): 0 issue ready or nothing new, 1 collection failed, 2 issue
        ready but not every output was written, 3 start failed (also: no such edition), 4 another copy works with the
        same data folder.
        """;

    /// <summary>Parses the arguments.</summary>
    /// <exception cref="FormatException">An unknown argument or a missing or invalid value.</exception>
    public static WebOptions Parse(IReadOnlyList<string> args)
    {
        string? data = null, edition = null;
        var port = DefaultPort;
        bool runOnce = false, openBrowser = true, help = false;
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--data":
                    data = Value(args, ref i);
                    break;
                case "--port":
                    var text = Value(args, ref i);
                    if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) || port is < 1 or > 65535)
                        throw new FormatException($"Not a port number: {text}");
                    break;
                case "--run":
                    runOnce = true;
                    break;
                case "--edition":
                    edition = Value(args, ref i);
                    break;
                case "--no-browser":
                    openBrowser = false;
                    break;
                case "--help" or "-h" or "-?":
                    help = true;
                    break;
                default:
                    throw new FormatException($"Unknown argument: {args[i]}");
            }
        }

        if (edition is not null && !runOnce)
            throw new FormatException("--edition goes with --run");
        return new WebOptions(data, port, runOnce, openBrowser && !runOnce, help) { Edition = edition };
    }

    private static string Value(IReadOnlyList<string> args, ref int i)
    {
        if (i + 1 >= args.Count || string.IsNullOrWhiteSpace(args[i + 1]))
            throw new FormatException($"{args[i]} needs a value");
        return args[++i];
    }
}
