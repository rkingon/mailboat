using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Mailboat.Css;

namespace Mailboat.Rendering;

/// <summary>
/// What a template rendered, made what a mail client reads: CSS on each element, what can't be there in one style block,
/// URLs whole, Outlook's buttons, the plain text.
/// </summary>
internal static partial class EmailPipeline
{
    /// <summary>Gmail shows this much of an email, then a link to the rest.</summary>
    internal const int GmailClips = 102 * 1024;

    /// <summary>Gmail drops the whole of an email's style blocks past this many characters.</summary>
    internal const int GmailStyles = 8192;

    /// <summary>What a primitive tells the pipeline of its element; gone from the email.</summary>
    internal const string Marker = "data-mailboat";

    public static InspectedEmail Run(string template, string? subject, string html, IReadOnlyList<Stylesheet> sheets, MailboatOptions options)
    {
        if (!html.Contains("<html", StringComparison.OrdinalIgnoreCase))
        {
            throw new EmailRenderException($"{template} renders no document, so clients would guess its encoding and width. Fix: put its markup in <EmailDocument>...</EmailDocument>.");
        }
        var line = LineBreaks().Replace(subject ?? "", " ").Trim();
        if (line.Length == 0)
        {
            throw new EmailRenderException($"{template}'s Subject is empty for this model. Fix: answer a subject for every model it's sent with.");
        }
        var values = new Values(sheets, options);
        var document = new HtmlParser().ParseDocument("<!DOCTYPE html>" + html);
        var findings = Findings(document, sheets);

        var head = Style(document, sheets, values, findings);
        Resolve(document, values);
        var text = PlainText.Of(document);
        if (Dark().IsMatch(head))
        {
            // Only where it's so: a client told an email has a dark look leaves its colours alone.
            foreach (var name in new[] { "color-scheme", "supported-color-schemes" })
            {
                var meta = document.CreateElement("meta");
                meta.SetAttribute("name", name);
                meta.SetAttribute("content", "light dark");
                document.Head!.AppendChild(meta);
            }
        }
        if (head.Length > 0)
        {
            var style = document.CreateElement("style");
            style.TextContent = head;
            document.Head!.AppendChild(style);
        }
        var rendered = Conditional(document.ToHtml());

        if (Encoding.UTF8.GetByteCount(rendered) is var size and > GmailClips)
        {
            findings.Add($"It's {(size / 1024).ToString(CultureInfo.InvariantCulture)} KB, and Gmail clips an email at 102 KB, hiding what follows. Fix: say less, or link to the rest.");
        }
        if (head.Length > GmailStyles)
        {
            findings.Add($"Its media queries, hover states and fonts come to {head.Length.ToString(CultureInfo.InvariantCulture)} characters, and Gmail drops them all past {GmailStyles.ToString(CultureInfo.InvariantCulture)}. Fix: fewer of them.");
        }
        return new(new(line, rendered, text), findings);
    }

    /// <summary>What the build couldn't see, read before the classes go: a class made at run time, an alt an attribute splat left out.</summary>
    private static List<string> Findings(IDocument document, IReadOnlyList<Stylesheet> sheets)
    {
        var findings = new List<string>();
        var known = sheets.SelectMany(s => s.Classes).ToHashSet(StringComparer.Ordinal);
        foreach (var name in document.All.SelectMany(e => e.ClassList).Distinct(StringComparer.Ordinal).Where(c => !known.Contains(c)))
        {
            findings.Add($"class=\"{name}\" is in no stylesheet of this email, so it does nothing. Fix: define .{name} in a shared .css file or the component's own .razor.css, or remove it.");
        }
        foreach (var image in document.QuerySelectorAll("img"))
        {
            var source = image.GetAttribute("src") ?? "";
            if (!image.HasAttribute("alt"))
            {
                findings.Add($"The image '{Short(source)}' has no alt, which is all a client that blocks images shows. Fix: Alt=\"<what it says>\", or Alt=\"\" for decoration.");
            }
            if (source.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || source.Split('?', '#')[0].EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            {
                findings.Add($"The image '{Short(source)}' is {(source.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? "a data: URL" : "an SVG")}, which Gmail and Outlook on Windows don't show. Fix: a hosted PNG, JPEG or GIF.");
            }
        }
        return findings;
    }

    /// <summary>MAIL002 and MAIL007 over what the build couldn't read: a style or a theme's value made at run time.</summary>
    private static IEnumerable<string> Breaks(IElement element, List<Won> always)
    {
        foreach (var won in always)
        {
            if (Support.Breaks(won.Property, won.Value) is var (why, instead))
            {
                yield return $"{won.Property}: {won.Value} on a <{element.LocalName}> {why}. Fix: {instead}.";
            }
            if (element.LocalName == "td" && Support.Margin(won.Property, won.Value))
            {
                yield return $"{won.Property}: {won.Value} is on a table cell, which has no margin. Fix: padding on it, or a margin on what's in it.";
            }
        }
    }

    private static string Short(string url) => url.Length <= 60 ? url : url[..57] + "...";

    /// <summary>Each element's own style written on it; what holds only under a condition answered as the head's style block.</summary>
    private static string Style(IDocument document, IReadOnlyList<Stylesheet> sheets, Values values, List<string> findings)
    {
        var cascade = new Cascade(sheets, values);
        var conditions = Conditions(sheets, values);
        var names = new Dictionary<(Condition, int, string), string>();
        var blocks = new Dictionary<(Condition Condition, int Layer), StringBuilder>();

        // Matched whole before any class goes: a selector reads an element's ancestors'.
        var styled = document.All.Where(e => document.Body!.Contains(e) || e == document.DocumentElement).Select(e => (Element: e, Claims: cascade.Of(e))).ToList();
        foreach (var (element, claims) in styled)
        {
            var always = claims.Under(Condition.Always);
            findings.AddRange(Breaks(element, always).Where(f => !findings.Contains(f)));
            // An element that gives its background to another: a button's link to its cell, the page's cell to the body.
            (IElement? behind, var button) = element.ParentElement?.GetAttribute(Marker) == "button" ? ((IElement?)element.ParentElement, true)
                : element.GetAttribute(Marker) == "page" ? (document.Body, false)
                : (null, false);
            var around = button ? element.Closest($"[{Marker}=button-space]") : null;
            var classes = new List<string>();
            var classesBehind = new List<string>();
            var classesAround = new List<string>();
            foreach (var (condition, layer, changed) in Cascade.Layered([.. conditions.Select(c => (c, claims.ChangedUnder(c)))])
                .SelectMany(c => c.GroupBy(w => w.Layer, w => w.Won).Select(l => (c.Key, l.Key, l.ToList())))
                .OrderBy(c => conditions.IndexOf(c.Item1)).ThenBy(c => c.Item2))
            {
                if (around is not null)
                {
                    Conditioned(Space(changed), condition, layer, classesAround);
                    changed.RemoveAll(Margin);
                }
                Conditioned(changed, condition, layer, classes);
                if (behind is not null)
                {
                    Conditioned([.. changed.Where(Background)], condition, layer, classesBehind);
                }
            }
            if (around is not null)
            {
                Add(around, "style", Written(Space(always)), ';');
                Add(around, "class", string.Join(' ', classesAround), ' ');
                always.RemoveAll(Margin);
            }
            Set(element, "style", Written(always));
            Set(element, "class", string.Join(' ', classes));
            if (behind is not null)
            {
                Add(behind, "style", button ? ButtonCell(always) : Written(always.Where(Background)), ';');
                Add(behind, "class", string.Join(' ', classesBehind), ' ');
            }
        }
        foreach (var marked in document.QuerySelectorAll($"[{Marker}]"))
        {
            marked.RemoveAttribute(Marker);
        }

        var head = new StringBuilder();
        foreach (var face in sheets.SelectMany(s => s.FontFaces).Distinct(StringComparer.Ordinal))
        {
            head.Append(values.Resolve(face, null));
        }
        foreach (var ((condition, _), block) in blocks.OrderBy(b => b.Key.Condition switch { { State: null } => 0, { Media: null } => 1, _ => 2 })
            .ThenBy(b => b.Key.Layer).ThenBy(b => conditions.IndexOf(b.Key.Condition)))
        {
            head.Append(condition.Media is null ? block : $"@media {condition.Media}{{{block}}}");
        }
        return head.ToString();

        void Conditioned(List<Won> changed, Condition condition, int layer, List<string> into)
        {
            if (changed.Count == 0)
            {
                return;
            }
            // Important, to win over the style on the element itself.
            var css = string.Join(';', changed.Select(c => $"{c.Property}:{c.Value}!important"));
            if (!names.TryGetValue((condition, layer, css), out var name))
            {
                names[(condition, layer, css)] = name = "m" + (names.Count + 1).ToString(CultureInfo.InvariantCulture);
                if (!blocks.TryGetValue((condition, layer), out var block))
                {
                    blocks[(condition, layer)] = block = new();
                }
                block.Append(CultureInfo.InvariantCulture, $".{name}{(condition.State is null ? "" : ":" + condition.State)}{{{css}}}");
            }
            into.Add(name);
        }
    }

    /// <summary>Every condition an element may look different under, in the order they're written, states after what holds without one.</summary>
    private static List<Condition> Conditions(IReadOnlyList<Stylesheet> sheets, Values values)
    {
        var written = sheets.SelectMany(s => s.Rules).Select(r => r.Condition).Distinct().ToList();
        var medias = written.Select(c => c.Media).OfType<string>().Concat(values.Medias).Distinct(StringComparer.Ordinal).ToList();
        var states = written.Select(c => c.State).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        return
        [
            .. medias.Select(m => new Condition(m, null)),
            .. states.Select(s => new Condition(null, s)),
            .. medias.SelectMany(m => states.Select(s => new Condition(m, s))),
        ];
    }

    private static string Written(IEnumerable<Won> won) => string.Join(';', won.Select(w => $"{w.Property}:{w.Value}"));

    private static void Set(IElement element, string attribute, string value)
    {
        if (value.Length == 0)
        {
            element.RemoveAttribute(attribute);
        }
        else
        {
            element.SetAttribute(attribute, value);
        }
    }

    private static void Add(IElement element, string attribute, string value, char separator)
    {
        if (value.Length > 0)
        {
            Set(element, attribute, element.GetAttribute(attribute) is { Length: > 0 } had ? $"{had}{separator}{value}" : value);
        }
    }

    private static bool Margin(Won won) => won.Property == "margin" || won.Property.StartsWith("margin-", StringComparison.Ordinal);

    /// <summary>
    /// A button's margin as the padding of the cell around it: on the link it would widen the coloured cell instead. What
    /// padding can't be, <c>auto</c> or below zero, is none.
    /// </summary>
    private static List<Won> Space(IEnumerable<Won> won) =>
        [.. won.Where(Margin).Select(w => w with
        {
            Property = "padding" + w.Property["margin".Length..],
            Value = string.Join(' ', w.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => v == "auto" || v[0] == '-' ? "0" : v)),
        })];

    private static bool Background(Won won) => won.Property is "background" or "background-color";

    /// <summary>
    /// The cell around a button's link: Outlook on Windows gives a link no padding, so its background and padding are drawn
    /// here. No conditional comment, which a forward can break and take the rest of the email with it.
    /// </summary>
    private static string ButtonCell(List<Won> link)
    {
        var cell = new List<string>();
        foreach (var won in link.Where(w => Background(w) || w.Property == "border-radius"))
        {
            cell.Add($"{won.Property}:{won.Value}");
        }
        string[] sides = ["0", "0", "0", "0"];
        foreach (var won in link)
        {
            if (won.Property == "padding" && won.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: >= 1 and <= 4 } p)
            {
                sides = [p[0], p.ElementAtOrDefault(1) ?? p[0], p.ElementAtOrDefault(2) ?? p[0], p.ElementAtOrDefault(3) ?? p.ElementAtOrDefault(1) ?? p[0]];
            }
            else if (Array.IndexOf(["padding-top", "padding-right", "padding-bottom", "padding-left"], won.Property) is var side and >= 0)
            {
                sides[side] = won.Value;
            }
        }
        cell.Add($"mso-padding-alt:{string.Join(' ', sides)}");
        return string.Join(';', cell);
    }

    private static void Resolve(IDocument document, Values values)
    {
        foreach (var (selector, attribute) in new[] { ("a[href],area[href]", "href"), ("img[src]", "src"), ("[background]", "background") })
        {
            foreach (var element in document.QuerySelectorAll(selector))
            {
                element.SetAttribute(attribute, values.Url(element.GetAttribute(attribute)!, $"<{element.LocalName} {attribute}>"));
            }
        }
    }

    /// <summary><see cref="MsoOnly"/>'s content made the comment Outlook alone reads; a comment within would end it early.</summary>
    private static string Conditional(string html) =>
        MsoContent().Replace(html, m => $"<!--[if mso]>{Comment().Replace(m.Groups[1].Value, "")}<![endif]-->");

    [GeneratedRegex($"<!--{MsoOnly.Start}-->(.*?)<!--{MsoOnly.End}-->", RegexOptions.Singleline)]
    private static partial Regex MsoContent();

    [GeneratedRegex(@"prefers-color-scheme\s*:\s*dark", RegexOptions.IgnoreCase)]
    private static partial Regex Dark();

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex(@"\s*[\r\n\u0085\u2028\u2029]+\s*")]
    private static partial Regex LineBreaks();
}
