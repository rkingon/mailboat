using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Mailboat.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Mailboat.Tests;

public sealed class AnalyzerTests
{
    private const string Css = """
        :root { --ink: #111111; --soft: rgba(0, 0, 0, 0.5); }
        .a { color: var(--ink); }
        .spaced { margin: 0 0 8px; }
        .flush { margin: 0; }
        """;

    [Theory]
    [InlineData("MAIL001", "<p class=\"a none\">x</p>")]
    [InlineData("MAIL001", "<Card Class=\"none\" />")]
    [InlineData("MAIL001", "<p class=\"other\">x</p>")]
    [InlineData("MAIL002", "<div style=\"display: flex\">x</div>")]
    [InlineData("MAIL002", "<div style=\"color: var(--soft)\">x</div>")]
    [InlineData("MAIL003", "<p style=\"color: var(--none)\">x</p>")]
    [InlineData("MAIL004", "<Image Src=\"/a.png\" Width=\"1\" />")]
    [InlineData("MAIL004", "<img src=\"/a.png\">")]
    [InlineData("MAIL005", "<script>x</script>")]
    [InlineData("MAIL005", "<button>x</button>")]
    [InlineData("MAIL005", "<p @onclick=\"@(() => Go(\"x\"))\">x</p>")]
    [InlineData("MAIL005", "<p onclick=\"go()\">x</p>")]
    [InlineData("MAIL005", "<Paragraph @rendermode=\"Mode\">x</Paragraph>")]
    [InlineData("MAIL006", "<Image Src=\"/a.svg\" Alt=\"\" Width=\"1\" />")]
    [InlineData("MAIL006", "<img src=\"data:image/png;base64,AA\" alt=\"\">")]
    [InlineData("MAIL007", "<Section class=\"spaced\">x</Section>")]
    [InlineData("MAIL007", "<Mailboat.Column style=\"margin-top: 4px\">x</Mailboat.Column>")]
    [InlineData("MAIL008", "<p style=\"color\">x</p>")]
    public void Markup_that_breaks_is_refused(string rule, string razor) => Assert.Equal([rule], Ids(("A.razor", razor), ("shared.css", Css), ("B.razor.css", ".other { color: red }")));

    [Theory]
    [InlineData("<p class=\"a\">x</p>")]
    [InlineData("<p class=\"own\">x</p>")]
    [InlineData("<p class=\"@Name none\">x</p>")]
    [InlineData("@* <script></script> *@ <!-- <img src=\"a.svg\"> -->")]
    [InlineData("<p>x</p>\n@code { string Html = \"<img src='a.svg'>}\"; char C = '}'; RenderFragment F => @<img src=\"a.svg\">; }")]
    [InlineData("@if (new List<Image>().Count == 0) { <p>x</p> }")]
    [InlineData("<Image Src=\"/a.png\" Alt=\"\" Width=\"1\" />")]
    [InlineData("<Image Src=\"@Url(\"a.svg\")\" @attributes=\"More\" />")]
    [InlineData("<Paragraph class=\"spaced\">x</Paragraph>")]
    [InlineData("<Section class=\"flush\">x</Section>")]
    [InlineData("<Button Href=\"/a\">x</Button>")]
    [InlineData("<p style=\"color: var(--none, red)\">x</p>")]
    [InlineData("<Card />")]
    public void Markup_that_holds_is_left_alone(string razor) => Assert.Empty(Ids(("A.razor", razor), ("A.razor.css", ".own { color: red }"), ("shared.css", Css)));

    [Fact]
    public void A_projects_own_component_of_a_primitives_name_is_its_own() =>
        Assert.Empty(Ids(("A.razor", "<Image Src=\"/a.png\" />"), ("Image.razor", "<p>x</p>")));

    [Theory]
    [InlineData("MAIL002", ".a { display: inline-grid }")]
    [InlineData("MAIL002", ".a { gap: 8px }")]
    [InlineData("MAIL002", ".a { float: left }")]
    [InlineData("MAIL002", ".a { position: absolute }")]
    [InlineData("MAIL002", ".a { width: calc(100% - 8px) }")]
    [InlineData("MAIL002", ".a { height: 100vh }")]
    [InlineData("MAIL002", ".a { height: 10dvh }")]
    [InlineData("MAIL002", ".a { color: rgba(0, 0, 0, 0.5) }")]
    [InlineData("MAIL002", ".a { color: rgb(0 0 0 / 50%) }")]
    [InlineData("MAIL002", ".a { color: #00000080 }")]
    [InlineData("MAIL002", ".a { color: oklch(0.5 0.1 200) }")]
    [InlineData("MAIL002", ".a { padding-inline: 8px }")]
    [InlineData("MAIL003", ".a { color: var(--none) }")]
    [InlineData("MAIL003", ".a { --ink: red }")]
    [InlineData("MAIL003", "@media (prefers-color-scheme: dark) { :root { --ink: red } } .a { color: var(--ink) }")]
    [InlineData("MAIL008", "@import \"a.css\";")]
    [InlineData("MAIL008", "@keyframes a { from { color: red } }")]
    [InlineData("MAIL008", "@supports (color: red) { .a { color: red } }")]
    [InlineData("MAIL008", ".a { .b { color: red } }")]
    [InlineData("MAIL008", ".a { @media (max-width: 1px) { color: red } }")]
    [InlineData("MAIL008", "@media (max-width: 1px) { @media (min-width: 1px) { .a { color: red } } }")]
    [InlineData("MAIL008", ".a::before { color: red }")]
    [InlineData("MAIL008", ".a:hover .b { color: red }")]
    [InlineData("MAIL008", ".a:visited { color: red }")]
    [InlineData("MAIL008", "> .a { color: red }")]
    [InlineData("MAIL008", ".a { color: red")]
    [InlineData("MAIL008", ".a { color }")]
    public void Css_that_breaks_is_refused(string rule, string css) => Assert.Equal([rule], Ids(("a.css", css)));

    [Theory]
    [InlineData("@charset \"utf-8\"; .a { color: rgb(1, 2, 3); font-size: 1rem }")]
    [InlineData(".a { border-radius: 8px; box-shadow: 0 1px 2px rgba(0, 0, 0, 0.1); max-width: 100% }")]
    [InlineData(".a { background-image: linear-gradient(rgba(0, 0, 0, 0.1), red) }")]
    [InlineData("@media (max-width: 600px) { .a { display: flex; width: calc(100% - 8px) } }")]
    [InlineData(".a:hover { color: rgba(0, 0, 0, 0.5) }")]
    [InlineData(".a > p:first-child, td.b + td { color: red }")]
    [InlineData(".a:not(.b), a[href^=\"https:\"] { color: red }")]
    [InlineData("@font-face { font-family: Harbor; src: url(https://a.example/calc(1).woff2) }")]
    [InlineData(".a { background-image: url(\"https://a.example/10vh.png\") }")]
    public void Css_that_holds_is_left_alone(string css) => Assert.Empty(Ids(("a.css", css)));

    [Theory]
    [InlineData(".a:not(.b), a[href^=\"https:\"] { color: red }")]
    [InlineData(".a > p:first-child, td.b + td ~ td, *, p:nth-child(2n+1), li:last-of-type:hover, :hover { color: red }")]
    public void A_selector_the_build_accepts_the_render_reads(string css) => Assert.NotEmpty(new Stylesheet("a.css", css).Rules);

    [Fact]
    public void What_is_wrong_is_marked_where_it_is_written()
    {
        var found = Assert.Single(Diagnostics(("A.razor", "<p>x</p>\n<p class=\"a none\">y</p>"), ("shared.css", Css)));
        Assert.Equal("(2,13)-(2,17)", found.Location.GetLineSpan() is var span ? $"({span.StartLinePosition.Line + 1},{span.StartLinePosition.Character + 1})-({span.EndLinePosition.Line + 1},{span.EndLinePosition.Character + 1})" : "");
    }

    [Fact]
    public void A_template_in_a_web_project_is_refused_and_its_pages_css_left_alone()
    {
        const string template = """
            using System.Collections.Generic;
            public sealed class Welcome : Mailboat.EmailTemplate<Welcome, string>
            {
                public override string Subject => "";
                public override IEnumerable<Mailboat.EmailSample<string>> Samples() => [];
            }
            """;
        Assert.Equal(["MAIL009"], Diagnostics(template, web: true, ("a.css", ".a { display: flex }")).Select(d => d.Id));
        Assert.Empty(Diagnostics(template, web: false));
        Assert.Empty(Diagnostics("public sealed class Page : Microsoft.AspNetCore.Components.ComponentBase;", web: true));
    }

    /// <summary>What's wrong, then the shape to write, then where to read why.</summary>
    [Fact]
    public void Every_message_says_its_fix_and_every_rule_its_section()
    {
        using var reader = new StreamReader(typeof(AnalyzerTests).Assembly.GetManifestResourceStream("rules.md")!);
        var sections = Regex.Matches(reader.ReadToEnd(), @"^## (MAIL\d+): (.+)$", RegexOptions.Multiline).Select(m => (m.Groups[1].Value, m.Groups[2].Value.TrimEnd()));
        var rules = new EmailAnalyzer().SupportedDiagnostics;

        Assert.Equal(rules.Select(r => (r.Id, r.Title.ToString(System.Globalization.CultureInfo.InvariantCulture))), sections);
        Assert.All(rules, r => Assert.Matches($@"^[^\n]+ Fix: [^\n]+\. \(dotnet mailboat explain {r.Id}\)$", r.MessageFormat.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.All(rules, r => Assert.Equal(DiagnosticSeverity.Error, r.DefaultSeverity));
    }

    [Fact]
    public void The_generator_embeds_each_sheet_with_its_component_and_drops_a_deleted_one()
    {
        var card = new Text("/p/Shared/Card.razor.css", ".a { content: \"\\201C\" }\n");
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new StylesheetGenerator().AsSourceGenerator()], [card, new Text("/p/emails.css", ".b { color: red }")], null, new Config(web: false));
        var compilation = Compilation("");

        driver = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);
        var both = Assert.Single(driver.GetRunResult().GeneratedTrees).ToString();
        Assert.Contains("\"Shared/Card.razor.css\", \".a { content: \\\"\\\\201C\\\" }\\n\", \"Harbor.Emails.Shared.Card\"", both);
        Assert.Contains("\"emails.css\", \".b { color: red }\", null", both);

        driver = driver.RemoveAdditionalTexts([card]).RunGenerators(compilation, TestContext.Current.CancellationToken);
        Assert.DoesNotContain("Card", Assert.Single(driver.GetRunResult().GeneratedTrees).ToString());
    }

    private static IEnumerable<string> Ids(params (string Path, string Text)[] files) => Diagnostics(files).Select(d => d.Id);

    private static ImmutableArray<Diagnostic> Diagnostics(params (string Path, string Text)[] files) => Diagnostics("", web: false, files);

    private static ImmutableArray<Diagnostic> Diagnostics(string source, bool web, params (string Path, string Text)[] files)
    {
        var options = new AnalyzerOptions([.. files.Select(f => new Text("/p/" + f.Path, f.Text))], new Config(web));
        return Compilation(source).WithAnalyzers([new EmailAnalyzer()], options).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult();
    }

    private static CSharpCompilation Compilation(string source) =>
        CSharpCompilation.Create("Harbor.Emails", [CSharpSyntaxTree.ParseText(source)],
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Where(p => !Path.GetFileName(p).StartsWith("Mailboat.", StringComparison.Ordinal) || Path.GetFileName(p) == "Mailboat.dll")
                .Select(p => MetadataReference.CreateFromFile(p)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private sealed class Text(string path, string text) : AdditionalText
    {
        public override string Path => path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private sealed class Config(bool web) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Values(new()
        {
            ["build_property.ProjectDir"] = "/p/",
            ["build_property.RootNamespace"] = "Harbor.Emails",
            ["build_property.UsingMicrosoftNETSdkWeb"] = web ? "true" : "",
        });

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;

        private sealed class Values(Dictionary<string, string> values) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? value) => values.TryGetValue(key, out value);
        }
    }
}
