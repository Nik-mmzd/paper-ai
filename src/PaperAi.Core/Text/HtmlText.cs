using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace PaperAi.Core.Text;

/// <summary>Converts HTML fragments to plain text with paragraph breaks.</summary>
public static class HtmlText
{
    private static readonly HashSet<string> BlockTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "section", "article", "header", "footer", "blockquote", "pre", "ul", "ol", "li", "table", "tr",
        "h1", "h2", "h3", "h4", "h5", "h6", "figure", "figcaption", "dl", "dt", "dd", "hr", "main", "aside",
    };

    private static readonly HashSet<string> SkippedTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "noscript", "template", "img", "svg", "picture", "video", "audio", "iframe", "object",
        "button", "form", "input", "select", "textarea", "nav",
    };

    /// <summary>Plain text of an HTML fragment.</summary>
    public static string ToText(string html)
    {
        var parser = new HtmlParser();
        var doc = parser.ParseDocument("<html><body>" + html + "</body></html>");
        return ToText(doc.Body!);
    }

    /// <summary>Plain text of an element.</summary>
    public static string ToText(IElement root)
    {
        var sb = new StringBuilder();
        Walk(root, sb);
        return TextTools.NormalizeWhitespace(sb.ToString());
    }

    private static void Walk(INode node, StringBuilder sb)
    {
        foreach (var child in node.ChildNodes)
        {
            switch (child)
            {
                case IText text:
                    sb.Append(text.Data.Replace('\n', ' ').Replace('\r', ' '));
                    break;
                case IElement el when SkippedTags.Contains(el.LocalName):
                    break;
                case IElement el when el.LocalName == "br":
                    sb.Append('\n');
                    break;
                case IElement el when BlockTags.Contains(el.LocalName):
                    sb.Append("\n\n");
                    if (el.LocalName == "li")
                        sb.Append("• ");
                    Walk(el, sb);
                    sb.Append("\n\n");
                    break;
                case IElement el:
                    Walk(el, sb);
                    break;
            }
        }
    }
}
