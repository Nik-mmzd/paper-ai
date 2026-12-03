namespace PaperAi.UI.Forms;

/// <summary>Lists edited as text, one item per line.</summary>
public static class TextLines
{
    /// <summary>Non-empty trimmed lines without repeats.</summary>
    public static List<string> Split(string? text) =>
        (text ?? "")
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>One item per line.</summary>
    public static string Join(IEnumerable<string> items) => string.Join('\n', items);

    /// <summary>Whether two texts hold the same lines.</summary>
    public static bool SameLines(string? a, IEnumerable<string> b) => Split(a).SequenceEqual(b.Select(x => x.Trim()).Where(x => x.Length > 0));

    /// <summary>Compares texts ignoring line endings and surrounding blanks.</summary>
    public static bool SameText(string? a, string? b) => Normalize(a) == Normalize(b);

    private static string Normalize(string? text) => string.Join('\n', (text ?? "").Replace("\r\n", "\n").Trim().Split('\n').Select(l => l.Trim()));
}
