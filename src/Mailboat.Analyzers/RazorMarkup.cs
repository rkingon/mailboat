using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Mailboat.Analyzers;

internal sealed class RazorAttribute(string name, int position, string? value, int valuePosition)
{
    public string Name { get; } = name;

    public int Position { get; } = position;

    /// <summary>As written; null for an attribute with none.</summary>
    public string? Value { get; } = value;

    public int ValuePosition { get; } = valuePosition;

    /// <summary>Whether the value is the text itself, with no C# in it.</summary>
    public bool Static => Value is not null && Value.IndexOf('@') < 0;
}

internal sealed class RazorTag(string name, int position, List<RazorAttribute> attributes)
{
    public string Name { get; } = name;

    public int Position { get; } = position;

    public List<RazorAttribute> Attributes { get; } = attributes;

    /// <summary>Whether attributes come from C# too, so one that isn't written here may still be there.</summary>
    public bool Splats => Attributes.Any(a => a.Name == "@attributes");

    /// <summary>By name in any case, as a component's parameter is matched.</summary>
    public RazorAttribute? Attribute(string name) => Attributes.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A .razor file's opening tags, read as far as the rules need: what C# decides is left to the render's own checks.</summary>
internal static class RazorMarkup
{
    public static List<RazorTag> Tags(string source)
    {
        var text = Masked(source);
        var tags = new List<RazorTag>();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '<' || i + 1 >= text.Length || !IsLetter(text[i + 1]))
            {
                continue;
            }
            var start = i;
            var end = i + 1;
            while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] is '.' or '-' or '_' or ':'))
            {
                end++;
            }
            var attributes = Attributes(text, ref end);
            // List<Image> in C#: a tag right after a name counts only if it has attributes.
            if (attributes is not null && (attributes.Count > 0 || start == 0 || !(char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_')))
            {
                var name = new string([.. text.Skip(start + 1).TakeWhile(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' or ':')]);
                tags.Add(new(name, start, attributes));
                i = end - 1;
            }
        }
        return tags;
    }

    /// <summary>The attributes up to the tag's end, which <paramref name="at"/> is left after; null where this is no tag.</summary>
    private static List<RazorAttribute>? Attributes(string text, ref int at)
    {
        var attributes = new List<RazorAttribute>();
        while (true)
        {
            while (at < text.Length && (char.IsWhiteSpace(text[at]) || text[at] == '/'))
            {
                at++;
            }
            if (at >= text.Length || text[at] == '<')
            {
                return null;
            }
            if (text[at] == '>')
            {
                at++;
                return attributes;
            }
            var start = at;
            while (at < text.Length && !char.IsWhiteSpace(text[at]) && text[at] is not ('=' or '>' or '/' or '<'))
            {
                at = text[at] == '(' ? CSharp.Close(text, at) : at + 1;
            }
            if (at == start)
            {
                return null;
            }
            var name = text.Substring(start, at - start);
            var equals = at;
            while (equals < text.Length && char.IsWhiteSpace(text[equals]))
            {
                equals++;
            }
            if (equals >= text.Length || text[equals] != '=')
            {
                attributes.Add(new(name, start, null, at));
                continue;
            }
            at = equals + 1;
            while (at < text.Length && char.IsWhiteSpace(text[at]))
            {
                at++;
            }
            var quote = at < text.Length && text[at] is '"' or '\'' ? text[at++] : '\0';
            var from = at;
            while (at < text.Length && (quote == '\0' ? !char.IsWhiteSpace(text[at]) && text[at] != '>' : text[at] != quote))
            {
                at = text[at] == '@' && at + 1 < text.Length && text[at + 1] == '(' ? CSharp.Close(text, at + 1) : at + 1;
            }
            at = Math.Min(at, text.Length);
            attributes.Add(new(name, start, text.Substring(from, at - from), from));
            if (quote != '\0' && at < text.Length)
            {
                at++;
            }
        }
    }

    /// <summary>Comments and code blocks blanked, every position kept.</summary>
    internal static string Masked(string text)
    {
        var result = new StringBuilder(text);
        for (var i = 0; i < text.Length; i++)
        {
            var end = At(text, i, "@*") ? After(text, i, "*@")
                : At(text, i, "<!--") ? After(text, i, "-->")
                : Code(text, i);
            if (end > i)
            {
                for (var j = i; j < end; j++)
                {
                    if (text[j] is not ('\n' or '\r'))
                    {
                        result[j] = ' ';
                    }
                }
                i = end - 1;
            }
        }
        return result.ToString();
    }

    /// <summary>The end of the <c>@code</c> or <c>@functions</c> block that starts at <paramref name="i"/>, or -1.</summary>
    private static int Code(string text, int i)
    {
        var length = At(text, i, "@code") ? 5 : At(text, i, "@functions") ? 10 : 0;
        if (length == 0 || (i > 0 && text[i - 1] == '@'))
        {
            return -1;
        }
        var open = i + length;
        while (open < text.Length && char.IsWhiteSpace(text[open]))
        {
            open++;
        }
        return open < text.Length && text[open] == '{' ? CSharp.Close(text, open) : -1;
    }

    private static bool At(string text, int i, string what) => string.CompareOrdinal(text, i, what, 0, what.Length) == 0;

    private static int After(string text, int i, string what) =>
        text.IndexOf(what, i, StringComparison.Ordinal) is var end and >= 0 ? end + what.Length : text.Length;

    private static bool IsLetter(char c) => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z');
}

/// <summary>Enough C# to find a bracket's end.</summary>
internal static class CSharp
{
    /// <summary>Just past the bracket that closes the one at <paramref name="open"/>, or the text's end.</summary>
    public static int Close(string text, int open)
    {
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '(' or '{' or '[':
                    depth++;
                    break;
                case ')' or '}' or ']':
                    if (--depth == 0)
                    {
                        return i + 1;
                    }
                    break;
                case '"':
                    i = StringEnd(text, i) - 1;
                    break;
                case '\'' when i + 2 < text.Length && (text[i + 1] == '\\' || text[i + 2] == '\''):
                    i = text.IndexOf('\'', i + (text[i + 1] == '\\' ? 3 : 2)) is var end and >= 0 ? end : text.Length;
                    break;
                case '/' when i + 1 < text.Length && text[i + 1] == '/':
                    i = text.IndexOf('\n', i) is var line and >= 0 ? line : text.Length;
                    break;
                case '/' when i + 1 < text.Length && text[i + 1] == '*':
                    i = text.IndexOf("*/", i + 2, StringComparison.Ordinal) is var comment and >= 0 ? comment + 1 : text.Length;
                    break;
            }
        }
        return text.Length;
    }

    private static int StringEnd(string text, int start)
    {
        var quotes = 0;
        while (start + quotes < text.Length && text[start + quotes] == '"')
        {
            quotes++;
        }
        if (quotes >= 3)
        {
            return text.IndexOf(new string('"', quotes), start + quotes, StringComparison.Ordinal) is var raw and >= 0 ? raw + quotes : text.Length;
        }
        var verbatim = start > 0 && (text[start - 1] == '@' || (text[start - 1] == '$' && start > 1 && text[start - 2] == '@'));
        for (var i = start + 1; i < text.Length; i++)
        {
            if (text[i] == '\\' && !verbatim)
            {
                i++;
            }
            else if (text[i] == '"')
            {
                if (verbatim && i + 1 < text.Length && text[i + 1] == '"')
                {
                    i++;
                    continue;
                }
                return i + 1;
            }
            else if (text[i] == '\n' && !verbatim)
            {
                return i;
            }
        }
        return text.Length;
    }
}
