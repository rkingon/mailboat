using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Mailboat.Analyzers;

/// <summary>
/// The CSS an email's layout or colour can't rest on, from caniemail.com: what Outlook on Windows or Gmail ignores and the
/// email breaks without. What only looks plainer there (corners, shadows) isn't here.
/// </summary>
internal static class Support
{
    private const string Rows = "<Row> with a <Column> for each part";
    private static readonly Regex Quoted = new(@"""[^""]*""|'[^']*'|url\([^)]*\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Function = new(@"(?<![\w-])(calc|min|max|clamp)\(", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Viewport = new(@"(?<![\w#-])-?[\d.]+([sld]?v(?:h|w|min|max|i|b))\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Colour = new(@"(?<![\w-])(rgba|hsla?|hwb|oklch|oklab|lch|lab|color|color-mix|light-dark)\(|(#(?:[0-9a-f]{8}|[0-9a-f]{4}))\b|(rgb)\((?=[^),]*[\s/][^,)]*\))",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Logical = new(@"^(margin|padding|border)-(inline|block)(-|$)|^(inset|(min-|max-)?(inline|block)-size)", RegexOptions.Compiled);

    private static readonly HashSet<string> Layout = new(StringComparer.Ordinal)
    {
        "gap", "row-gap", "column-gap", "order", "align-items", "align-content", "align-self", "justify-content", "justify-items", "justify-self",
        "place-content", "place-items", "place-self",
    };

    /// <summary>What breaks and what to write instead, or null.</summary>
    /// <param name="value">With its variables' values in place.</param>
    public static (string Why, string Instead)? Breaks(string property, string value)
    {
        if (property == "display" && value.ToLowerInvariant() is "flex" or "inline-flex" or "grid" or "inline-grid"
            || property is "flex" or "grid" || property.StartsWith("flex-", StringComparison.Ordinal) || property.StartsWith("grid-", StringComparison.Ordinal) || Layout.Contains(property))
        {
            return ("lays out nothing in Outlook on Windows", Rows);
        }
        if (property == "float" && !value.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            return ("is ignored by Outlook on Windows", Rows);
        }
        if (property == "position" && !value.Equals("static", StringComparison.OrdinalIgnoreCase))
        {
            return ("is ignored by Gmail and Outlook", "lay it out in the flow, with <Row>, <Column> and padding");
        }
        if (Logical.IsMatch(property))
        {
            return ("is ignored by Gmail and Outlook", "the physical side it means, as padding-left");
        }
        var bare = Quoted.Replace(value, "");
        if (Function.Match(bare) is { Success: true } function)
        {
            return ($"uses {function.Groups[1].Value.ToLowerInvariant()}(), which Outlook on Windows drops with the whole declaration", "the length it comes to, in px or %");
        }
        if (Viewport.Match(bare) is { Success: true } viewport)
        {
            return ($"is in {viewport.Groups[1].Value.ToLowerInvariant()}, which Outlook on Windows drops", "px, or % of what it's in");
        }
        // Outlook draws neither shadows nor CSS gradients, whatever their colour.
        if (property is not ("box-shadow" or "text-shadow" or "background-image") && Colour.IsMatch(bare))
        {
            return ("is a colour Outlook on Windows can't read", "the opaque colour it looks like, as #rrggbb");
        }
        return null;
    }

    /// <summary>Whether a value sets a margin at all.</summary>
    public static bool Margin(string property, string value) => (property == "margin" || property.StartsWith("margin-", StringComparison.Ordinal))
        && value.Split([' '], StringSplitOptions.RemoveEmptyEntries).Any(v => !(v.TrimStart('0', '.') is "" or "px" or "em" or "rem" or "%" or "pt"));

    /// <summary>What a client strips an element for, and what to write instead; null where it's kept.</summary>
    public static (string What, string Instead)? Stripped(string element) => element switch
    {
        "script" => ("<script> is code", "nothing runs in an email: link to a page that does it"),
        "form" or "input" or "button" or "select" or "textarea" => ($"<{element}> is a form's", "<Button Href=\"<your page>\"> to a page with the form"),
        "iframe" or "object" or "embed" => ($"<{element}> embeds a page", "<Anchor> or a linked <Image> to it"),
        "style" => ("<style> in the body is a sheet", "a .css file of the project, which is inlined"),
        "link" => ("<link> loads a sheet", "a .css file of the project, which is inlined; for a link to a page, <Anchor>"),
        "svg" or "canvas" => ($"<{element}> is a drawing", "<Image> of a hosted PNG"),
        _ => null,
    };
}
