using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PaperAi.Core.Llm;

/// <summary>Tolerant extraction of a JSON object from a model answer.</summary>
public static partial class JsonAnswer
{
    private static readonly JsonDocumentOptions Options = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>
    /// Finds the first JSON object in the text: plain JSON, JSON in a code fence, JSON after reasoning
    /// (<c>&lt;think&gt;</c> blocks are skipped) or JSON surrounded by prose. Returns <c>null</c> if there is none.
    /// </summary>
    public static JsonObject? TryParseObject(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        text = ThinkBlock().Replace(text, "");
        var fence = CodeFence().Match(text);
        if (fence.Success && TryParse(fence.Groups[1].Value) is { } fenced)
            return fenced;

        for (var start = text.IndexOf('{'); start >= 0; start = text.IndexOf('{', start + 1))
        {
            var end = FindMatchingBrace(text, start);
            if (end < 0)
                break;
            if (TryParse(text[start..(end + 1)]) is { } obj)
                return obj;
        }

        return null;
    }

    /// <summary>Reads a string property, trimmed; <c>null</c> when missing or empty.</summary>
    public static string? GetString(JsonObject obj, string name)
    {
        var node = Find(obj, name);
        if (node is null)
            return null;
        var value = node.GetValueKind() switch
        {
            JsonValueKind.String => node.GetValue<string>(),
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => node.ToJsonString(),
            _ => null,
        };
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>Reads an integer property given as a number or a numeric string.</summary>
    public static int? GetInt(JsonObject obj, string name)
    {
        var node = Find(obj, name);
        if (node is null)
            return null;
        return node.GetValueKind() switch
        {
            JsonValueKind.Number => node.GetValue<double>() is var d && !double.IsNaN(d) ? (int)Math.Round(d) : null,
            JsonValueKind.String => double.TryParse(node.GetValue<string>(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var v) ? (int)Math.Round(v) : null,
            _ => null,
        };
    }

    /// <summary>Reads an array property.</summary>
    public static JsonArray? GetArray(JsonObject obj, string name) => Find(obj, name) as JsonArray;

    private static JsonNode? Find(JsonObject obj, string name)
    {
        if (obj.TryGetPropertyValue(name, out var node))
            return node;
        foreach (var (key, value) in obj)
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                return value;
        }

        return null;
    }

    private static JsonObject? TryParse(string candidate)
    {
        try
        {
            return JsonNode.Parse(candidate, documentOptions: Options) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int FindMatchingBrace(string text, int start)
    {
        var depth = 0;
        var inString = false;
        for (var i = start; i < text.Length; i++)
        {
            var ch = text[i];
            if (inString)
            {
                if (ch == '\\')
                    i++;
                else if (ch == '"')
                    inString = false;
                continue;
            }

            switch (ch)
            {
                case '"':
                    inString = true;
                    break;
                case '{':
                    depth++;
                    break;
                case '}':
                    depth--;
                    if (depth == 0)
                        return i;
                    break;
            }
        }

        return -1;
    }

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ThinkBlock();

    [GeneratedRegex(@"```(?:json)?\s*(\{.*?\})\s*```", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex CodeFence();
}
