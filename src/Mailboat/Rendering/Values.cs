using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Mailboat.Rendering;

/// <summary>A declaration's value as a client can read it: no variable, no rem, no URL relative to a page there isn't.</summary>
internal sealed partial class Values
{
    private readonly Dictionary<string, string> _always = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, (string Value, int Order)>> _byMedia = new(StringComparer.Ordinal);
    private readonly Uri? _baseUrl;

    public Values(IEnumerable<Stylesheet> sheets, MailboatOptions options)
    {
        _baseUrl = options.BaseUrl;
        // An !important one wins over any that isn't, so it's set after them.
        foreach (var (order, (media, variable)) in sheets.SelectMany(s => s.Variables).OrderBy(v => v.Variable.Important).Index())
        {
            if (media is null)
            {
                _always[variable.Property] = variable.Value;
                if (variable.Important)
                {
                    foreach (var changed in _byMedia.Values)
                    {
                        changed.Remove(variable.Property);
                    }
                }
                continue;
            }
            if (!_byMedia.TryGetValue(media, out var into))
            {
                _byMedia[media] = into = new(StringComparer.Ordinal);
            }
            into[variable.Property] = (variable.Value, order);
        }
        foreach (var (name, value) in options.Theme)
        {
            if (!_always.ContainsKey(name))
            {
                throw new EmailRenderException($"The theme sets {name}, a variable no stylesheet of this email declares. Fix: declare it with its default, :root {{ {name}: <value>; }}, in a shared .css file, or correct the name.");
            }
            if (value.IndexOfAny(['<', '>', '{', '}', ';', '\\', '"']) >= 0)
            {
                throw new EmailRenderException($"The theme's {name} is '{value}', which isn't one CSS value. Fix: a value alone, with no <, >, braces, ';', '\\' or '\"'.");
            }
            _always[name] = value;
        }
    }

    /// <summary>The media queries that change a variable, so what's written with it changes there too.</summary>
    public IEnumerable<string> Medias => _byMedia.Keys;

    public string Resolve(string value, string? media) => Resolve(value, media, out _);

    /// <param name="order">Where the last of the media query's own variables in it was set, or -1 with none.</param>
    public string Resolve(string value, string? media, out int order)
    {
        order = -1;
        var resolved = value.Contains("var(", StringComparison.OrdinalIgnoreCase) ? Variables(value, media, [], ref order) : value;
        if (resolved.Contains("rem", StringComparison.OrdinalIgnoreCase))
        {
            // Outlook on Windows reads no rem; an email has no root size but the clients' own 16 pixels.
            resolved = Rem().Replace(resolved, m => m.Groups[1].Success
                ? (decimal.Parse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture) * 16).ToString("0.####", CultureInfo.InvariantCulture) + "px"
                : m.Value);
        }
        if (resolved.Contains("url(", StringComparison.OrdinalIgnoreCase))
        {
            resolved = CssUrl().Replace(resolved, m => $"url('{Url(m.Groups[2].Value.Trim(), "url()")}')");
        }
        // A style attribute is written in double quotes.
        return resolved.Contains('\'', StringComparison.Ordinal) ? resolved : resolved.Replace('"', '\'');
    }

    /// <summary>A link's or an image's address as an inbox can follow it.</summary>
    public string Url(string url, string where)
    {
        var trimmed = url.Trim();
        // A sending service's own placeholder, which it fills in.
        if (trimmed.Length == 0 || trimmed[0] == '#' || trimmed.StartsWith("{{", StringComparison.Ordinal) || trimmed.StartsWith("*|", StringComparison.Ordinal)
            || trimmed.StartsWith("<%", StringComparison.Ordinal) || trimmed[0] == '%')
        {
            return url;
        }
        var scheme = Scheme().Match(trimmed);
        if (scheme.Success)
        {
            return scheme.Groups[1].Value.ToLowerInvariant() is "javascript" or "vbscript" or "file"
                ? throw new EmailRenderException($"{where} is '{trimmed}', which no mail client opens. Fix: an https:// address.")
                : trimmed;
        }
        return _baseUrl is null
            ? throw new EmailRenderException($"{where} is '{trimmed}', relative to a page an email doesn't have. Fix: set where the app's links live, services.AddMailboat(o => o.BaseUrl = new Uri(\"https://<your-app>/\")), or write the address whole.")
            : new Uri(_baseUrl, trimmed).AbsoluteUri;
    }

    private string Variables(string value, string? media, HashSet<string> resolving, ref int order)
    {
        var result = new StringBuilder();
        for (var i = 0; i < value.Length;)
        {
            var start = value.IndexOf("var(", i, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
            {
                return result.Append(value, i, value.Length - i).ToString();
            }
            result.Append(value, i, start - i);
            var end = Close(value, start + 3);
            var inside = value[(start + 4)..end];
            var comma = inside.IndexOf(',', StringComparison.Ordinal);
            var name = (comma < 0 ? inside : inside[..comma]).Trim();
            var found = _always.GetValueOrDefault(name);
            if (media is not null && _byMedia.TryGetValue(media, out var changed) && changed.TryGetValue(name, out var set))
            {
                found = set.Value;
                order = Math.Max(order, set.Order);
            }
            if (found is null && comma < 0)
            {
                throw new EmailRenderException($"{name} is a variable no stylesheet of this email declares. Fix: :root {{ {name}: <value>; }} in a shared .css file, or a fallback, var({name}, <value>).");
            }
            if (found is not null && !resolving.Add(name))
            {
                throw new EmailRenderException($"{name} is a variable whose value comes back to itself. Fix: give it a value of its own.");
            }
            result.Append(Variables(found ?? inside[(comma + 1)..].Trim(), media, resolving, ref order));
            resolving.Remove(name);
            i = Math.Min(end + 1, value.Length);
        }
        return result.ToString();
    }

    private static int Close(string value, int open)
    {
        var depth = 0;
        for (var i = open; i < value.Length; i++)
        {
            depth += value[i] switch { '(' => 1, ')' => -1, _ => 0 };
            if (depth == 0)
            {
                return i;
            }
        }
        return value.Length;
    }

    // What's quoted or a url() is matched first and left alone.
    [GeneratedRegex(@"""[^""]*""|'[^']*'|url\([^)]*\)|(?<![\w.#-])(-?(?:\d+\.?\d*|\.\d+))rem\b", RegexOptions.IgnoreCase)]
    private static partial Regex Rem();

    [GeneratedRegex(@"url\(\s*(['""]?)(.*?)\1\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex CssUrl();

    [GeneratedRegex(@"^([A-Za-z][A-Za-z0-9+.-]*):")]
    private static partial Regex Scheme();
}
