using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Mailboat.Css;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Mailboat.Analyzers;

/// <summary>Holds a templates project's markup and CSS to what mail clients show. What C# decides, the render checks.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class EmailAnalyzer : DiagnosticAnalyzer
{
    private static readonly Regex ClassName = new(@"\.(-?[A-Za-z_][\w-]*)", RegexOptions.Compiled);
    private static readonly Regex Variable = new(@"var\(\s*(--[\w-]+)\s*(,?)", RegexOptions.Compiled);
    private static readonly Regex Substituted = new(@"var\(\s*(--[\w-]+)\s*(?:,[^()]*)?\)", RegexOptions.Compiled);
    private static readonly Regex Bracketed = new(@"\[[^\]]*\]", RegexOptions.Compiled);
    private static readonly Regex Pseudo = new(@":([A-Za-z-]+)", RegexOptions.Compiled);
    private static readonly Regex State = new(@"(?<!:):(hover|active|focus)$", RegexOptions.Compiled);
    private static readonly Regex Readable = new(@"^[\w\s.#>+~*:()\-\\]+$", RegexOptions.Compiled);

    private static readonly HashSet<string> Structural = new(StringComparer.OrdinalIgnoreCase)
    {
        "first-child", "last-child", "only-child", "nth-child", "nth-last-child", "first-of-type", "last-of-type", "only-of-type", "nth-of-type",
        "nth-last-of-type", "not", "empty",
    };

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
    [
        Rules.ClassUndefined, Rules.Unsupported, Rules.VariableUndefined, Rules.ImageAlt, Rules.Dropped, Rules.ImageSource, Rules.CellMargin,
        Rules.Uncarried, Rules.WebProject,
    ];

    public override void Initialize(AnalysisContext context)
    {
        // A template's class is Razor's to generate.
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var project = new Project(start.Options.AnalyzerConfigOptionsProvider.GlobalOptions);
            if (project.Web)
            {
                start.RegisterSymbolAction(Template, SymbolKind.NamedType);
            }
            else
            {
                start.RegisterCompilationEndAction(end => new Check(end, project).Run());
            }
        });
    }

    private static void Template(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        for (var b = type.BaseType; b is not null && !type.IsAbstract; b = b.BaseType)
        {
            if (b is { Name: "EmailTemplate", Arity: 2, ContainingNamespace: { Name: "Mailboat", ContainingNamespace.IsGlobalNamespace: true } })
            {
                context.ReportDiagnostic(Diagnostic.Create(Rules.WebProject, type.Locations[0], type.Name));
                return;
            }
        }
    }

    /// <summary>A sheet, and what it defines.</summary>
    private sealed class Sheet
    {
        /// <summary>The .razor file it's beside, or null for a shared one.</summary>
        public string? Component { get; }

        public AdditionalText? File { get; }

        public SourceText? Text { get; }

        public CssSheet Css { get; }

        public HashSet<string> Classes { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, string> Variables { get; } = new(StringComparer.Ordinal);

        public Sheet(string css, string? component, AdditionalText? file = null, SourceText? text = null)
        {
            (Component, File, Text, Css) = (component, file, text, CssSheet.Parse(css));
            foreach (var (rule, media) in Of(Css))
            {
                foreach (Match name in ClassName.Matches(Bracketed.Replace(rule.Selector!, "")))
                {
                    Classes.Add(name.Groups[1].Value);
                }
                if (!media && CssSheet.Split(rule.Selector!, ',').Contains(":root"))
                {
                    foreach (var declaration in rule.Declarations.Where(d => d.Property.StartsWith("--", StringComparison.Ordinal)))
                    {
                        Variables[declaration.Property] = declaration.Value;
                    }
                }
            }
        }

        public static IEnumerable<(CssNode Rule, bool Media)> Of(CssSheet sheet) =>
            sheet.Nodes.Where(n => n.Selector is not null).Select(n => (n, false))
                .Concat(sheet.Nodes.Where(n => n.At == "media").SelectMany(n => n.Children).Where(n => n.Selector is not null).Select(n => (n, true)));
    }

    private sealed class Check
    {
        private readonly CompilationAnalysisContext _context;
        private readonly List<Sheet> _sheets = [];
        private readonly List<Sheet> _referenced = [];
        private readonly List<(AdditionalText File, SourceText Text)> _razor = [];
        private readonly HashSet<string> _components;

        public Check(CompilationAnalysisContext context, Project project)
        {
            _context = context;
            foreach (var file in context.Options.AdditionalFiles)
            {
                if (file.GetText(context.CancellationToken) is not { } text)
                {
                    continue;
                }
                if (file.Path.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
                {
                    _sheets.Add(new(text.ToString(), StylesheetGenerator.Component(file.Path), file, text));
                }
                else if (file.Path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
                {
                    _razor.Add((file, text));
                }
            }
            _components = new(_razor.Select(r => Path.GetFileNameWithoutExtension(r.File.Path)), StringComparer.Ordinal);
            foreach (var attribute in context.Compilation.SourceModule.ReferencedAssemblySymbols.SelectMany(a => a.GetAttributes()))
            {
                if (attribute is { AttributeClass: { Name: "EmailStylesheetAttribute", ContainingNamespace.Name: "Mailboat" }, ConstructorArguments.Length: 3 }
                    && attribute.ConstructorArguments[1].Value is string css && attribute.ConstructorArguments[2].Value is null)
                {
                    _referenced.Add(new(css, null));
                }
            }
        }

        public void Run()
        {
            foreach (var sheet in _sheets)
            {
                Stylesheet(sheet);
            }
            foreach (var (file, text) in _razor)
            {
                foreach (var tag in RazorMarkup.Tags(text.ToString()))
                {
                    Tag(file, text, tag);
                }
            }
        }

        /// <summary>The sheets a component's markup, or its own sheet, can rest on: shared ones, a referenced project's, its own.</summary>
        private IEnumerable<Sheet> Visible(string? component) => _referenced.Concat(_sheets.Where(s => s.Component is null || s.Component == component));

        private void Stylesheet(Sheet sheet)
        {
            foreach (var problem in sheet.Css.Problems)
            {
                Report(Rules.Uncarried, sheet, problem.Position, 1, $"This isn't CSS: {problem.Message}", "write it as a rule, .<class> { <property>: <value>; }");
            }
            foreach (var node in sheet.Css.Nodes)
            {
                Node(sheet, node, media: false);
            }
        }

        private void Node(Sheet sheet, CssNode node, bool media)
        {
            if (node.At is not null)
            {
                if (node.At == "media" && !media)
                {
                    foreach (var stray in node.Declarations)
                    {
                        Report(Rules.Uncarried, sheet, stray.Position, stray.Property.Length, $"'{stray.Property}' is in @media but in no rule", "put it in one, .<class> { ... }");
                    }
                    foreach (var child in node.Children)
                    {
                        Node(sheet, child, media: true);
                    }
                }
                else if (media || node.At is not ("font-face" or "charset"))
                {
                    var (what, instead) = node.At switch
                    {
                        "media" => ("@media in @media is one no client reads", "one query with both conditions, joined by and"),
                        "import" => ("@import loads a sheet an email can't", "put the .css file in the project: every one is read"),
                        "layer" => ("@layer is one no client reads", "write the rules outside it: a later or more specific one wins"),
                        "supports" => ("@supports is one Gmail and Outlook drop with what's in it", "write what every client reads, and the rest under @media"),
                        _ => ($"@{node.At} is one mail clients drop", "leave it out: only @media and @font-face reach an inbox"),
                    };
                    Report(Rules.Uncarried, sheet, node.Position, node.At.Length + 1, what, instead);
                }
                return;
            }
            foreach (var child in node.Children)
            {
                Report(Rules.Uncarried, sheet, child.Position, 1, $"'{child.Selector ?? "@" + child.At}' is nested in '{node.Selector}'", "write it as a rule of its own, with its whole selector");
            }
            var state = false;
            foreach (var selector in CssSheet.Split(node.Selector!, ','))
            {
                if (Unmatched(selector) is var (why, fix))
                {
                    Report(Rules.Uncarried, sheet, node.Position, 1, why, fix);
                }
                state |= State.IsMatch(selector);
            }
            foreach (var declaration in node.Declarations)
            {
                if (declaration.Property.StartsWith("--", StringComparison.Ordinal) && node.Selector != ":root")
                {
                    Report(Rules.VariableUndefined, sheet, declaration.Position, declaration.Property.Length,
                        $"{declaration.Property} is declared on '{node.Selector}', and an email's variables are read from :root alone",
                        $":root {{ {declaration.Property}: {declaration.Value}; }}");
                }
                Declaration(sheet.File!, sheet.Text!, sheet.Component, declaration, declaration.Position, always: !media && !state);
            }
        }

        /// <summary>Why a selector can't be matched against an email's markup as it's sent, or null.</summary>
        private static (string Why, string Fix)? Unmatched(string selector)
        {
            if (selector == ":root")
            {
                return null;
            }
            if (selector.Contains("::"))
            {
                return ($"'{selector}' is a pseudo-element, which has no element to carry its style", "an element of its own in the markup");
            }
            var rest = Bracketed.Replace(State.Replace(selector, ""), "");
            foreach (Match pseudo in Pseudo.Matches(rest))
            {
                if (!Structural.Contains(pseudo.Groups[1].Value))
                {
                    return pseudo.Groups[1].Value.ToLowerInvariant() is "hover" or "active" or "focus"
                        ? ($"'{selector}' styles an element by another's :{pseudo.Groups[1].Value}", "put the state on the element it styles, .<class>:hover")
                        : ($"'{selector}' reads :{pseudo.Groups[1].Value}, which nothing knows as the email is sent", "a class on the element");
                }
            }
            return selector.Length == 0 || (rest.Length > 0 && !Readable.IsMatch(rest)) || selector[0] is '>' or '+' or '~'
                ? ($"'{selector}' isn't a selector", ".<class>, or elements and classes joined by a space, >, + or ~")
                : null;
        }

        /// <param name="always">Whether it holds with no media query and no state, so in clients that read neither.</param>
        private void Declaration(AdditionalText file, SourceText text, string? component, CssDeclaration declaration, int position, bool always)
        {
            var variables = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in Visible(component).SelectMany(s => s.Variables))
            {
                variables[pair.Key] = pair.Value;
            }
            foreach (Match use in Variable.Matches(declaration.Value))
            {
                var name = use.Groups[1].Value;
                if (use.Groups[2].Length == 0 && !variables.ContainsKey(name))
                {
                    Report(Rules.VariableUndefined, file, text, position, declaration.Property.Length, $"{name} has no value: no :root this file's emails carry declares it outside a media query",
                        $":root {{ {name}: <value>; }} in a shared .css file, or a fallback, var({name}, <value>)");
                }
            }
            if (!always || declaration.Property.StartsWith("--", StringComparison.Ordinal))
            {
                return;
            }
            var value = declaration.Value;
            for (var depth = 0; depth < 8 && value.Contains("var("); depth++)
            {
                value = Substituted.Replace(value, m => variables.TryGetValue(m.Groups[1].Value, out var v) ? v : "");
            }
            if (Support.Breaks(declaration.Property, value) is var (why, instead))
            {
                Report(Rules.Unsupported, file, text, position, declaration.Property.Length, $"{declaration.Property}: {declaration.Value}", why, instead);
            }
        }

        private void Tag(AdditionalText file, SourceText text, RazorTag tag)
        {
            var html = char.IsLower(tag.Name[0]);
            var primitive = html ? null
                : tag.Name.StartsWith("Mailboat.", StringComparison.Ordinal) ? tag.Name.Substring("Mailboat.".Length)
                : _components.Contains(tag.Name) ? null : tag.Name;

            if (html && Support.Stripped(tag.Name) is var (what, instead))
            {
                Report(Rules.Dropped, file, text, tag.Position, tag.Name.Length + 1, what, instead);
            }
            foreach (var attribute in tag.Attributes)
            {
                if (attribute.Name.StartsWith("@on", StringComparison.Ordinal) || attribute.Name.StartsWith("@bind", StringComparison.Ordinal) || attribute.Name == "@rendermode"
                    || (html && attribute.Name.Length > 2 && attribute.Name.StartsWith("on", StringComparison.OrdinalIgnoreCase)))
                {
                    Report(Rules.Dropped, file, text, attribute.Position, attribute.Name.Length, $"{attribute.Name} is code", "nothing runs in an email: <Button Href=\"<your page>\"> to a page that does it");
                }
            }

            if (tag.Name == "img" || primitive == "Image")
            {
                if (tag.Attribute("alt") is null && !tag.Splats)
                {
                    Report(Rules.ImageAlt, file, text, tag.Position, tag.Name.Length + 1, tag.Name, html ? "alt" : "Alt");
                }
                if (tag.Attribute("src") is { Static: true } source)
                {
                    var url = source.Value!.Trim();
                    var kind = url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? "a data: URL"
                        : url.Split('?', '#')[0].EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ? "an SVG" : null;
                    if (kind is not null)
                    {
                        Report(Rules.ImageSource, file, text, source.ValuePosition, source.Value.Length, kind);
                    }
                }
            }

            var cell = tag.Name == "td" || primitive is "Section" or "Container" or "Column" or "EmailDocument";
            if (tag.Attribute("class") is { Static: true } classes)
            {
                Classes(file, text, tag, classes, cell);
            }
            if (tag.Attribute("style") is { Static: true } style)
            {
                const string open = "x{";
                var own = CssSheet.Parse($"{open}{style.Value}}}");
                foreach (var problem in own.Problems)
                {
                    Report(Rules.Uncarried, file, text, style.ValuePosition, style.Value!.Length, $"This style isn't CSS: {problem.Message}", "style=\"<property>: <value>; <property>: <value>\"");
                }
                foreach (var declaration in own.Nodes.SelectMany(n => n.Declarations))
                {
                    var position = style.ValuePosition + declaration.Position - open.Length;
                    Declaration(file, text, file.Path, declaration, position, always: true);
                    if (cell && Support.Margin(declaration.Property, declaration.Value))
                    {
                        Report(Rules.CellMargin, file, text, position, declaration.Property.Length, tag.Name, "its style", $"{declaration.Property}: {declaration.Value}");
                    }
                }
            }
        }

        private void Classes(AdditionalText file, SourceText text, RazorTag tag, RazorAttribute classes, bool cell)
        {
            var visible = Visible(file.Path).ToList();
            foreach (Match word in Regex.Matches(classes.Value!, @"\S+"))
            {
                var name = word.Value;
                var position = classes.ValuePosition + word.Index;
                if (!visible.Exists(s => s.Classes.Contains(name)))
                {
                    var elsewhere = _sheets.Find(s => s.Classes.Contains(name))?.Component;
                    Report(Rules.ClassUndefined, file, text, position, name.Length, name,
                        elsewhere is null ? "" : $" (only {Path.GetFileName(elsewhere)}.css has it, which an email carries only when it uses that component)", Path.GetFileName(file.Path) + ".css");
                }
                else if (cell && visible.SelectMany(s => Sheet.Of(s.Css)).Where(r => !r.Media && CssSheet.Split(r.Rule.Selector!, ',').Contains("." + name))
                    .SelectMany(r => r.Rule.Declarations).FirstOrDefault(d => Support.Margin(d.Property, d.Value)) is { } margin)
                {
                    Report(Rules.CellMargin, file, text, position, name.Length, tag.Name, "." + name, $"{margin.Property}: {margin.Value}");
                }
            }
        }

        private void Report(DiagnosticDescriptor rule, Sheet sheet, int position, int length, params object[] says) =>
            Report(rule, sheet.File!, sheet.Text!, position, length, says);

        private void Report(DiagnosticDescriptor rule, AdditionalText file, SourceText text, int position, int length, params object[] says)
        {
            var start = Math.Min(position, text.Length);
            var span = new TextSpan(start, Math.Min(length, text.Length - start));
            _context.ReportDiagnostic(Diagnostic.Create(rule, Location.Create(file.Path, span, text.Lines.GetLinePositionSpan(span)), says));
        }
    }
}
