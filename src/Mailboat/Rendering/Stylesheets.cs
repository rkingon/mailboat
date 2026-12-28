using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AngleSharp.Css;
using AngleSharp.Css.Dom;
using AngleSharp.Css.Parser;
using Mailboat.Css;

namespace Mailboat.Rendering;

/// <summary>When a rule applies: under a media query, in a state (<c>hover</c>), both, or always.</summary>
internal readonly record struct Condition(string? Media, string? State)
{
    public static readonly Condition Always = new(null, null);

    /// <summary>Whether a rule under <paramref name="other"/> applies wherever this holds.</summary>
    public bool Implies(Condition other) => (other.Media is null || other.Media == Media) && (other.State is null || other.State == State);
}

/// <summary>One selector of a rule, ready to match, with what the cascade orders it by.</summary>
internal sealed record StyleRule(ISelector Selector, Priority Specificity, Condition Condition, IReadOnlyList<CssDeclaration> Declarations);

/// <summary>A sheet read once: its rules, its variables and what goes to the head as written.</summary>
internal sealed partial class Stylesheet
{
    private static readonly ConditionalWeakTable<Assembly, IReadOnlyList<(string? Component, Stylesheet Sheet)>> Read = [];

    internal static readonly Stylesheet Own = new("Mailboat", Defaults.Css);

    public List<StyleRule> Rules { get; } = [];

    public List<(string? Media, CssDeclaration Variable)> Variables { get; } = [];

    public List<string> FontFaces { get; } = [];

    /// <summary>Every class a selector names, whatever it matches.</summary>
    public HashSet<string> Classes { get; } = new(StringComparer.Ordinal);

    internal Stylesheet(string path, string css)
    {
        var selectors = new CssSelectorParser();
        var sheet = CssSheet.Parse(css);
        if (sheet.Problems is [var problem, ..])
        {
            throw Unreadable(path, problem.Message);
        }
        foreach (var node in sheet.Nodes)
        {
            Add(node, media: null);
        }

        void Add(CssNode node, string? media)
        {
            if (node.At == "media" && media is null)
            {
                foreach (var child in node.Children)
                {
                    Add(child, node.Prelude);
                }
            }
            else if (node.At == "font-face" && media is null)
            {
                FontFaces.Add($"@font-face{{{string.Join(';', node.Declarations.Select(d => $"{d.Property}:{d.Value}"))}}}");
            }
            else if (node.At == "charset")
            {
                return;
            }
            else if (node.Selector is null || node.Children.Count > 0)
            {
                throw Unreadable(path, $"@{node.At ?? node.Children[0].At ?? "nesting"} can't be inlined");
            }
            else
            {
                foreach (var written in CssSheet.Split(node.Selector, ','))
                {
                    foreach (Match name in ClassName().Matches(written))
                    {
                        Classes.Add(name.Groups[1].Value);
                    }
                    if (written == ":root")
                    {
                        Variables.AddRange(node.Declarations.Where(d => d.Property.StartsWith("--", StringComparison.Ordinal)).Select(d => (media, d)));
                    }
                    var state = State().Match(written);
                    var selector = selectors.ParseSelector(state.Success ? written[..state.Index] is { Length: > 0 } rest ? rest : "*" : written)
                        ?? throw Unreadable(path, $"'{written}' isn't a selector");
                    var declarations = node.Declarations.Where(d => !d.Property.StartsWith("--", StringComparison.Ordinal)).ToList();
                    if (declarations.Count > 0)
                    {
                        // The state is a pseudo-class like any other to the cascade, though it isn't matched.
                        Rules.Add(new(selector, state.Success ? selector.Specificity + Priority.OneClass : selector.Specificity, new(media, state.Success ? state.Groups[1].Value : null), declarations));
                    }
                }
            }
        }
    }

    /// <summary>
    /// The sheets of an email that created <paramref name="components"/>, in cascade order: Mailboat's own, then each
    /// assembly's by name, the template's last, its shared sheets before those beside a component, each by path.
    /// </summary>
    public static IReadOnlyList<Stylesheet> For(Type template, IEnumerable<Type> components)
    {
        var types = components.SelectMany(Chain).ToHashSet();
        var names = types.Select(t => t.FullName!.Split('`')[0]).ToHashSet(StringComparer.Ordinal);
        return
        [
            Own,
            .. types.Select(t => t.Assembly).Distinct().OrderBy(a => a == template.Assembly).ThenBy(a => a.FullName, StringComparer.Ordinal)
                .SelectMany(a => Read.GetValue(a, Sheets)).Where(s => s.Component is null || names.Contains(s.Component)).Select(s => s.Sheet),
        ];
    }

    private static IEnumerable<Type> Chain(Type type)
    {
        for (var t = type; t is not null && t != typeof(object); t = t.BaseType)
        {
            yield return t.IsGenericType ? t.GetGenericTypeDefinition() : t;
        }
    }

    private static IReadOnlyList<(string? Component, Stylesheet Sheet)> Sheets(Assembly assembly) =>
        [.. assembly.GetCustomAttributes<EmailStylesheetAttribute>().OrderBy(s => s.Component is not null).ThenBy(s => s.Path, StringComparer.Ordinal)
            .Select(s => (s.Component, new Stylesheet(s.Path, s.Css)))];

    private static EmailRenderException Unreadable(string path, string why) =>
        new($"{path} can't be inlined: {why}. Fix: correct it as the build says (MAIL008), in the project that has the file.");

    [GeneratedRegex(@"\.(-?[A-Za-z_][\w-]*)")]
    private static partial Regex ClassName();

    [GeneratedRegex(@"(?<!:):(hover|active|focus)$")]
    private static partial Regex State();
}
