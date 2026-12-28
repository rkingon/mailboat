using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Mailboat.Css;

/// <summary>One declaration as it was written: a property no parser knows (<c>mso-line-height-rule</c>) is kept.</summary>
internal sealed class CssDeclaration(string property, string value, bool important, int position)
{
    /// <summary>Lowercased, but for a custom property (<c>--Brand</c>), whose name is case-sensitive.</summary>
    public string Property { get; } = property;

    public string Value { get; } = value;

    public bool Important { get; } = important;

    public int Position { get; } = position;
}

/// <summary>A rule (<see cref="Selector"/> set) or an at-rule (<see cref="At"/> set), with what's in its braces.</summary>
internal sealed class CssNode(int position)
{
    public int Position { get; } = position;

    /// <summary>A rule's selector list, whitespace collapsed; null for an at-rule.</summary>
    public string? Selector { get; set; }

    /// <summary>An at-rule's name, lowercased, without its <c>@</c>; null for a rule.</summary>
    public string? At { get; set; }

    public string Prelude { get; set; } = "";

    public List<CssDeclaration> Declarations { get; } = [];

    public List<CssNode> Children { get; } = [];
}

/// <summary>What the parser couldn't read as CSS, and where.</summary>
internal sealed class CssProblem(string message, int position)
{
    public string Message { get; } = message;

    public int Position { get; } = position;
}

/// <summary>
/// A stylesheet read for inlining. One source, compiled into the renderer and the build's rules, so a sheet the build
/// accepts is the sheet a send reads.
/// </summary>
internal sealed class CssSheet
{
    public List<CssNode> Nodes { get; } = [];

    public List<CssProblem> Problems { get; } = [];

    public static CssSheet Parse(string text)
    {
        var sheet = new CssSheet();
        new Reader(Uncommented(text), sheet).Nodes(sheet.Nodes, inside: null);
        return sheet;
    }

    /// <summary>Comments blanked to spaces, so every position still names its place in the file.</summary>
    internal static string Uncommented(string text)
    {
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] is '"' or '\'')
            {
                var end = StringEnd(text, i);
                result.Append(text, i, end - i);
                i = end - 1;
            }
            else if (text[i] == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                var end = close < 0 ? text.Length : close + 2;
                for (; i < end; i++)
                {
                    result.Append(text[i] is '\n' or '\r' ? text[i] : ' ');
                }
                i--;
            }
            else
            {
                result.Append(text[i]);
            }
        }
        return result.ToString();
    }

    /// <summary>Splits on <paramref name="separator"/> outside strings, parentheses and brackets.</summary>
    internal static IEnumerable<string> Split(string text, char separator)
    {
        var start = 0;
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '"' or '\'':
                    i = StringEnd(text, i) - 1;
                    break;
                case '\\':
                    i++;
                    break;
                case '(' or '[':
                    depth++;
                    break;
                case ')' or ']':
                    depth--;
                    break;
                case var c when c == separator && depth <= 0:
                    yield return text.Substring(start, i - start).Trim();
                    start = i + 1;
                    break;
            }
        }
        yield return text.Substring(start).Trim();
    }

    private static int StringEnd(string text, int start)
    {
        for (var i = start + 1; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                i++;
            }
            else if (text[i] == text[start])
            {
                return i + 1;
            }
            else if (text[i] == '\n')
            {
                return i;
            }
        }
        return text.Length;
    }

    private static string Collapsed(string text) =>
        string.Join(" ", text.Split([' ', '\t', '\r', '\n', '\f'], StringSplitOptions.RemoveEmptyEntries));

    private sealed class Reader(string text, CssSheet sheet)
    {
        private int _at;

        /// <summary>
        /// Rules, at-rules and, inside a block, declarations, up to the block's end. <paramref name="inside"/> is the block's
        /// own node, null for the sheet.
        /// </summary>
        public void Nodes(List<CssNode> into, CssNode? inside)
        {
            while (true)
            {
                while (_at < text.Length && (char.IsWhiteSpace(text[_at]) || text[_at] == ';'))
                {
                    _at++;
                }
                if (_at >= text.Length)
                {
                    if (inside is not null)
                    {
                        sheet.Problems.Add(new("a block is never closed with }", inside.Position));
                    }
                    return;
                }
                if (text[_at] == '}')
                {
                    _at++;
                    if (inside is not null)
                    {
                        return;
                    }
                    sheet.Problems.Add(new("a } closes no block", _at - 1));
                    continue;
                }
                var start = _at;
                var stop = Next();
                var written = text.Substring(start, stop - start);
                var opens = stop < text.Length && text[stop] == '{';
                _at = opens || (stop < text.Length && text[stop] == ';') ? stop + 1 : stop;
                if (written[0] == '@')
                {
                    var name = new string([.. written.Skip(1).TakeWhile(c => char.IsLetterOrDigit(c) || c == '-')]);
                    var node = new CssNode(start) { At = name.ToLowerInvariant(), Prelude = Collapsed(written.Substring(1 + name.Length)) };
                    if (opens)
                    {
                        Nodes(node.Children, node);
                    }
                    into.Add(node);
                }
                else if (opens)
                {
                    var node = new CssNode(start) { Selector = Collapsed(written) };
                    Nodes(node.Children, node);
                    into.Add(node);
                }
                else if (inside is null)
                {
                    sheet.Problems.Add(new($"'{Collapsed(written)}' is no rule: it has no {{ }}", start));
                }
                else
                {
                    Declaration(inside, written, start);
                }
            }
        }

        private void Declaration(CssNode inside, string written, int start)
        {
            var colon = written.IndexOf(':');
            var name = colon < 0 ? "" : written.Substring(0, colon).Trim();
            var value = colon < 0 ? "" : written.Substring(colon + 1).Trim();
            if (name.Length == 0 || value.Length == 0 || name.Any(char.IsWhiteSpace))
            {
                sheet.Problems.Add(new($"'{Collapsed(written)}' is no declaration: write property: value;", start));
                return;
            }
            var important = false;
            var bang = value.LastIndexOf('!');
            if (bang >= 0 && value.Substring(bang + 1).Trim().Equals("important", StringComparison.OrdinalIgnoreCase))
            {
                important = true;
                value = value.Substring(0, bang).Trim();
            }
            inside.Declarations.Add(new(name.StartsWith("--", StringComparison.Ordinal) ? name : name.ToLowerInvariant(), Collapsed(value), important, start));
        }

        /// <summary>The next <c>{</c>, <c>}</c> or <c>;</c> outside a string or parentheses, or the end.</summary>
        private int Next()
        {
            var depth = 0;
            for (var i = _at; i < text.Length; i++)
            {
                switch (text[i])
                {
                    case '"' or '\'':
                        i = StringEnd(text, i) - 1;
                        break;
                    case '\\':
                        i++;
                        break;
                    case '(':
                        depth++;
                        break;
                    case ')':
                        depth--;
                        break;
                    case '{' or '}':
                    case ';' when depth <= 0:
                        return i;
                }
            }
            return text.Length;
        }
    }
}
