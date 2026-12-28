using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace Mailboat.Rendering;

/// <summary>The email's text part, from the markup every client but Outlook shows.</summary>
internal sealed partial class PlainText
{
    private static readonly HashSet<string> Paragraphs = new(StringComparer.Ordinal) { "p", "h1", "h2", "h3", "h4", "h5", "h6", "ul", "ol", "blockquote", "pre", "hr" };
    private static readonly HashSet<string> Lines = new(StringComparer.Ordinal) { "table", "div", "tr", "li", "center" };

    private readonly StringBuilder _text = new();
    private int _breaks = 2;
    /// <summary>What goes before the next words on this line.</summary>
    private string _between = "";

    public static string Of(IDocument document)
    {
        var text = new PlainText();
        text.Children(document.Body!);
        return text._text.ToString().TrimEnd() + "\n";
    }

    private void Children(INode parent)
    {
        var outlooks = false;
        foreach (var node in parent.ChildNodes)
        {
            if (node is IComment comment)
            {
                outlooks = comment.Data == MsoOnly.Start || (outlooks && comment.Data != MsoOnly.End);
            }
            else if (!outlooks)
            {
                Node(node);
            }
        }
    }

    private void Node(INode node)
    {
        if (node is IText text)
        {
            Words(text.Data);
            return;
        }
        if (node is not IElement element || element.LocalName is "style" or "script" or "head" or "title" || (element.GetAttribute("style") ?? "").Contains("display:none", StringComparison.Ordinal))
        {
            return;
        }
        var lines = Paragraphs.Contains(element.LocalName) ? 2 : Lines.Contains(element.LocalName) ? 1 : 0;
        Break(lines);
        switch (element.LocalName)
        {
            case "td" or "th":
                Cell(element);
                break;
            case "br":
                _text.Append('\n');
                _breaks++;
                _between = "";
                break;
            case "hr":
                Write("---");
                break;
            case "img" when element.GetAttribute("alt") is { Length: > 0 } alt && element.Closest("a") is not null:
                // A linked image's alt is all that says where its link goes.
                Words(alt);
                break;
            case "li":
                Write(element.ParentElement is { LocalName: "ol" } list
                    ? $"{(list.Children.TakeWhile(c => c != element).Count() + 1).ToString(CultureInfo.InvariantCulture)}. "
                    : "- ");
                Children(element);
                break;
            case "a":
                var start = _text.Length;
                Children(element);
                var said = _text.ToString(start, _text.Length - start).Trim();
                if (element.GetAttribute("href") is { Length: > 0 } href && href[0] != '#')
                {
                    var address = href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) || href.StartsWith("tel:", StringComparison.OrdinalIgnoreCase)
                        ? href[(href.IndexOf(':', StringComparison.Ordinal) + 1)..]
                        : href;
                    if (said.Length == 0)
                    {
                        Words(address);
                    }
                    else if (said != address)
                    {
                        _between = "";
                        Write($" ({address})");
                    }
                }
                break;
            default:
                Children(element);
                break;
        }
        Break(lines);
    }

    /// <summary>A row of plain cells is a line (<c>Fender  $18.00</c>); one with blocks in it is laid out, each cell below the last.</summary>
    private void Cell(IElement cell)
    {
        if (cell.ParentElement!.Children.Any(c => c.QuerySelector("p,h1,h2,h3,h4,h5,h6,ul,ol,table,div,blockquote,pre,hr") is not null))
        {
            Break(1);
            Children(cell);
            Break(1);
            return;
        }
        _between = "  ";
        Children(cell);
    }

    private void Words(string text)
    {
        var collapsed = Whitespace().Replace(text, " ");
        if (collapsed.StartsWith(' ') && _between.Length == 0)
        {
            _between = " ";
        }
        if (collapsed.Trim() is { Length: > 0 } words)
        {
            Write(words);
            _between = collapsed.EndsWith(' ') ? " " : "";
        }
    }

    private void Write(string text)
    {
        if (_breaks == 0)
        {
            _text.Append(_between);
        }
        _between = "";
        _breaks = 0;
        _text.Append(text);
    }

    /// <summary>At least <paramref name="lines"/> line breaks before what's next, those already there counted.</summary>
    private void Break(int lines)
    {
        for (; _breaks < lines; _breaks++)
        {
            _text.Append('\n');
        }
        _between = lines == 0 ? _between : "";
    }

    // A no-break space is a space here; the zero-width characters that shape HTML's layout say nothing.
    [GeneratedRegex(@"[\s\u00A0\u200B\u200C\u200D\u2060\uFEFF]+")]
    private static partial Regex Whitespace();
}
