using System.Text.RegularExpressions;

namespace Mailboat.Tests;

public sealed class PipelineTests
{
    private static InspectedEmail Run(string css, string body, MailboatOptions? options = null) =>
        EmailPipeline.Run("Test", "Subject", $"<html><head></head><body>{body}</body></html>", [Stylesheet.Own, new Stylesheet("test.css", css)], options ?? new());

    private static string Body(string css, string body, MailboatOptions? options = null)
    {
        var html = Run(css, body, options).Email.Html;
        return html[(html.IndexOf("<body>", StringComparison.Ordinal) + 6)..html.IndexOf("</body>", StringComparison.Ordinal)];
    }

    private static string Head(string css, string body) =>
        Run(css, body).Email.Html is var html && html.IndexOf("<style>", StringComparison.Ordinal) is var start and >= 0
            ? html[(start + 7)..html.IndexOf("</style>", StringComparison.Ordinal)] : "";

    [Theory]
    [InlineData("p { color: red } .a { color: blue } p { color: green }", "<p class=\"a\">x</p>", "color:blue")]
    [InlineData(".a { color: red } .b { color: blue }", "<p class=\"b a\">x</p>", "color:blue")]
    [InlineData(".a { color: red !important } p.a.b { color: blue }", "<p class=\"a b\">x</p>", "color:red")]
    [InlineData(".a { color: red }", "<p class=\"a\" style=\"color: blue\">x</p>", "color:blue")]
    [InlineData(".a { color: red !important }", "<p class=\"a\" style=\"color: blue\">x</p>", "color:red")]
    [InlineData(".a { color: red !important }", "<p class=\"a\" style=\"color: blue !important\">x</p>", "color:blue")]
    [InlineData(".a { padding: 8px } p { padding-left: 0 }", "<p class=\"a\">x</p>", "padding:8px")]
    [InlineData("p { padding: 8px } .a { padding-left: 0 }", "<p class=\"a\">x</p>", "padding:8px;padding-left:0")]
    [InlineData("p { padding-left: 0 } .a { padding: 8px }", "<p class=\"a\">x</p>", "padding:8px")]
    [InlineData("/* .a { color: red } */ .a { mso-line-height-rule: exactly }", "<p class=\"a\">x</p>", "mso-line-height-rule:exactly")]
    [InlineData(".a { font-size: 1.5rem; margin: 0 .25rem }", "<p class=\"a\">x</p>", "font-size:24px;margin:0 4px")]
    [InlineData(".a { font-family: \"Segoe UI\", sans-serif }", "<p class=\"a\">x</p>", "font-family:'Segoe UI', sans-serif")]
    public void The_cascade_decides_what_an_element_carries(string css, string body, string style) =>
        Assert.Equal($"<p style=\"{style}\">x</p>", Body(css, body));

    [Theory]
    [InlineData("ul > li { color: red }", "<ul><li style=\"color:red\">x</li></ul>")]
    [InlineData("li:first-child { color: red }", "<ul><li style=\"color:red\">x</li></ul>")]
    [InlineData("ol li { color: red }", "<ul><li>x</li></ul>")]
    public void A_selector_reads_the_elements_around(string css, string expected) =>
        Assert.Equal(expected, Body(css, "<ul><li>x</li></ul>"));

    [Fact]
    public void A_projects_plain_element_rule_wins_over_a_primitives_default() =>
        Assert.Contains("margin:0;", Body("p { margin: 0 }", "<p class=\"mailboat-paragraph\">x</p>") .Replace("\"", ";", StringComparison.Ordinal));

    [Fact]
    public void Variables_resolve_through_each_other_and_fall_back()
    {
        Assert.Equal("<p style=\"color:red\">x</p>", Body(":root { --a: var(--b); --b: red } .a { color: var(--a) }", "<p class=\"a\">x</p>"));
        Assert.Equal("<p style=\"color:rgb(1, 2, 3)\">x</p>", Body(".a { color: var(--none, rgb(1, 2, 3)) }", "<p class=\"a\">x</p>"));
    }

    [Theory]
    [InlineData(".a { color: var(--none) }", "--none is a variable no stylesheet")]
    [InlineData(":root { --a: var(--b); --b: var(--a) } .a { color: var(--a) }", "comes back to itself")]
    public void A_variable_without_a_value_refuses_to_render(string css, string why)
    {
        var refused = Assert.Throws<EmailRenderException>(() => Body(css, "<p class=\"a\">x</p>"));
        Assert.Contains(why, refused.Message);
        Assert.Contains("Fix:", refused.Message);
    }

    [Fact]
    public void A_dark_variable_changes_every_rule_that_uses_it() =>
        Assert.Equal("@media (prefers-color-scheme: dark){.m1{color:white!important}}",
            Head(":root { --ink: black } @media (prefers-color-scheme: dark) { :root { --ink: white } } .a { color: var(--ink) } .b { font-weight: bold }", "<p class=\"a\">x</p><p class=\"b\">y</p>"));

    [Fact]
    public void A_dark_variable_leaves_what_a_stronger_rule_decides() =>
        Assert.Equal("", Head(":root { --ink: black } @media (prefers-color-scheme: dark) { :root { --ink: white } } p { color: var(--ink) } .a { color: red }", "<p class=\"a\">x</p>"));

    [Fact]
    public void A_narrower_query_can_put_back_what_a_wider_one_changed()
    {
        var head = Head(".a { color: black } @media (max-width: 600px) { .a { color: red } } @media (max-width: 400px) { .a { color: black } }", "<p class=\"a\">x</p>");
        Assert.Equal("@media (max-width: 600px){.m1{color:red!important}}@media (max-width: 400px){.m2{color:black!important}}", head);
    }

    [Theory]
    [InlineData("D { .a { color: white } } P { .a { color: black } } D { .a { color: red } }", "P{.m{color:black!important}}D{.m{color:red!important}}")]
    [InlineData("D { .a { color: red } } P { .a { color: black } } D { .b { margin: 0 } }", "D{.m{color:red!important}}P{.m{color:black!important}}")]
    [InlineData("D { p.a { color: red } } P { .a { color: black } }", "P{.m{color:black!important}}D{.m{color:red!important}}")]
    [InlineData("P { .a { font-size: 14px } } D { .a { color: white } }", "P{.m{font-size:14px!important}}D{.m{color:white!important}}")]
    [InlineData("D { p.a { padding: 4px } } P { .a { padding-left: 0 } }", "P{.m{padding-left:0!important}}D{.m{padding:4px!important}}")]
    [InlineData("D { :root { --ink: white } } P { :root { --ink: black } } D { :root { --ink: red } } .a { color: var(--ink) }", "P{.m{color:black!important}}D{.m{color:red!important}}")]
    [InlineData("D { :root { --ink: white } } .a { color: var(--ink) } P { p.a { color: black } }", "D{.m{color:white!important}}P{.m{color:black!important}}")]
    public void Of_two_queries_that_hold_at_once_the_stronger_rule_is_written_last(string css, string head)
    {
        static string Queries(string text) => text.Replace("D{", "@media (prefers-color-scheme: dark){", StringComparison.Ordinal).Replace("P{", "@media (max-width: 600px){", StringComparison.Ordinal);
        Assert.Equal(Queries(head), Regex.Replace(Head(":root { --ink: blue } " + Queries(css.Replace(" {", "{", StringComparison.Ordinal)), "<p class=\"a\">x</p>"), @"\.m\d", ".m"));
    }

    [Theory]
    [InlineData(":root { --ink: red !important; --ink: blue }")]
    [InlineData(":root { --ink: red !important } @media (max-width: 600px) { :root { --ink: blue } }")]
    public void An_important_variable_stays(string css) =>
        Assert.Contains("<body><p style=\"color:red\">x</p>", Run(css + " .a { color: var(--ink) }", "<p class=\"a\">x</p>").Email.Html);

    [Theory]
    [InlineData("<div style=\"display:flex\">x</div>", "display: flex on a <div>")]
    [InlineData("<div class=\"themed\">x</div>", "rgba(0, 0, 0, .5) on a <div>")]
    [InlineData("<table><tbody><tr><td style=\"margin:4px\">x</td></tr></tbody></table>", "no margin")]
    public void A_style_made_at_run_time_is_held_to_what_the_build_holds_css_to(string body, string says)
    {
        var options = new MailboatOptions { Theme = new Dictionary<string, string> { ["--ink"] = "rgba(0, 0, 0, .5)" } };
        var finding = Assert.Single(Run(":root { --ink: red } .themed { color: var(--ink) }", body + body, options).Findings);
        Assert.Contains(says, finding);
        Assert.Contains("Fix:", finding);
    }

    [Fact]
    public void A_media_rule_the_cascade_beats_is_not_carried() =>
        Assert.Equal("", Head("p.a { color: black } @media (max-width: 600px) { p { color: red } }", "<p class=\"a\">x</p>"));

    [Fact]
    public void A_shorthand_in_a_query_brings_the_longhand_that_refines_it() =>
        Assert.Equal("@media (max-width: 600px){.m1{padding:4px!important;padding-left:0!important}}",
            Head("@media (max-width: 600px) { p { padding: 4px } } .a { padding-left: 0 }", "<p class=\"a\">x</p>"));

    [Fact]
    public void A_state_is_a_class_of_its_own() =>
        Assert.Equal(".m1:hover{color:red!important}", Head(".a:hover { color: red }", "<a class=\"a\">x</a>"));

    [Fact]
    public void A_dark_state_is_carried_only_where_the_two_apart_show_something_else()
    {
        Assert.DoesNotContain("{.m3", Head(".a:hover { color: red } @media (prefers-color-scheme: dark) { .a { color: white } }", "<a class=\"a\">x</a>"));
        Assert.EndsWith("@media (prefers-color-scheme: dark){.m3:hover{color:white!important}}",
            Head(".a:hover { color: red } @media (prefers-color-scheme: dark) { a.a.a { color: white } }", "<a class=\"a\">x</a>"), StringComparison.Ordinal);
    }

    [Fact]
    public void Fonts_go_to_the_head() =>
        Assert.Equal("@font-face{font-family:Harbor;src:url('https://app.example/harbor.woff2')}",
            Run("@font-face { font-family: Harbor; src: url(/harbor.woff2) }", "<p>x</p>", new() { BaseUrl = new Uri("https://app.example/") }).Email.Html is var html
                ? html[(html.IndexOf("<style>", StringComparison.Ordinal) + 7)..html.IndexOf("</style>", StringComparison.Ordinal)] : "");

    [Fact]
    public void A_buttons_cell_carries_what_outlook_draws_it_by()
    {
        var body = Body(".a { background-color: red; padding: 8px 16px; padding-left: 20px } @media (prefers-color-scheme: dark) { .a { background-color: blue; color: white } }",
            "<table><tbody><tr><td data-mailboat=\"button\"><a class=\"a\" href=\"https://x.example\">x</a></td></tr></tbody></table>");
        Assert.Contains("<td style=\"background-color:red;mso-padding-alt:8px 16px 8px 20px\" class=\"m2\">", body);
        Assert.DoesNotContain("data-mailboat", body);
    }

    private const string Button = "<table><tbody><tr><td data-mailboat=\"button-space\"><table><tbody><tr><td data-mailboat=\"button\"><a class=\"mailboat-button a\" href=\"https://x.example\">x</a></td></tr></tbody></table></td></tr></tbody></table>";

    [Theory]
    [InlineData("", "0 0 16px")]
    [InlineData(".a { margin: 0 }", "0")]
    [InlineData(".a { margin: -4px auto 8px }", "0 0 8px")]
    public void A_buttons_margin_is_the_padding_around_it(string css, string space)
    {
        var body = Body(css, Button);
        Assert.StartsWith($"<table><tbody><tr><td style=\"padding:{space}\"><table>", body, StringComparison.Ordinal);
        Assert.DoesNotContain("margin", body);
    }

    [Fact]
    public void A_buttons_margin_in_a_query_is_around_it_too() =>
        Assert.Equal("@media (max-width: 600px){.m1{padding-bottom:4px!important}}", Head("@media (max-width: 600px) { .a { margin-bottom: 4px } }", Button));

    [Fact]
    public void Dark_mode_is_claimed_only_by_an_email_that_has_it()
    {
        const string claim = "<meta name=\"color-scheme\" content=\"light dark\">";
        const string dark = "@media (prefers-color-scheme: dark) { .a { color: white } }";
        Assert.Contains(claim, Run(dark, "<p class=\"a\">x</p>").Email.Html);
        Assert.DoesNotContain("color-scheme", Run(dark, "<p>x</p>").Email.Html);
        Assert.DoesNotContain("color-scheme", Run("@media (max-width: 600px) { .a { color: red } }", "<p class=\"a\">x</p>").Email.Html);
    }

    [Fact]
    public void Urls_are_made_whole()
    {
        var body = Body("", "<a href=\"/a?b=c\">x</a><a href=\"mailto:a@b.example\">y</a><a href=\"{{unsubscribe}}\">z</a><img src=\"logo.png\" alt=\"\">", new() { BaseUrl = new Uri("https://app.example/") });
        Assert.Contains("href=\"https://app.example/a?b=c\"", body);
        Assert.Contains("href=\"mailto:a@b.example\"", body);
        Assert.Contains("href=\"{{unsubscribe}}\"", body);
        Assert.Contains("src=\"https://app.example/logo.png\"", body);
    }

    [Theory]
    [InlineData("<a href=\"/a\">x</a>", "relative to a page")]
    [InlineData("<a href=\"javascript:alert(1)\">x</a>", "no mail client opens")]
    [InlineData("<p style=\"color\">x</p>", "isn't CSS")]
    public void What_an_inbox_cannot_follow_refuses_to_render(string body, string why)
    {
        var refused = Assert.Throws<EmailRenderException>(() => Body("", body));
        Assert.Contains(why, refused.Message);
        Assert.Contains("Fix:", refused.Message);
    }

    [Fact]
    public void Outlooks_own_content_is_styled_then_hidden_from_the_rest()
    {
        var email = Run(".a { color: red }", "<!--mailboat:mso--><a class=\"a\" href=\"/a\">Outlook</a><!-- note --><!--/mailboat:mso--><!--[if !mso]><!--><p>Others</p><!--<![endif]-->",
            new() { BaseUrl = new Uri("https://app.example/") }).Email;
        Assert.Contains("<!--[if mso]><a class=\"\" href=\"https://app.example/a\" style=\"color:red\">Outlook</a><![endif]--><!--[if !mso]><!--><p>Others</p><!--<![endif]-->", email.Html.Replace("<a href", "<a class=\"\" href", StringComparison.Ordinal));
        Assert.Equal("Others\n", email.Text);
    }

    [Theory]
    [InlineData("<h1>Hi</h1>  <p>One\n two<br>three</p>", "Hi\n\nOne two\nthree\n")]
    [InlineData("<p>Go <a href=\"https://a.example\">there</a>.</p>", "Go there (https://a.example).\n")]
    [InlineData("<p><a href=\"https://a.example\">https://a.example</a></p>", "https://a.example\n")]
    [InlineData("<p><a href=\"mailto:a@b.example\">a@b.example</a></p>", "a@b.example\n")]
    [InlineData("<ul><li>One</li><li>Two</li></ul><ol><li>One</li><li>Two</li></ol>", "- One\n- Two\n\n1. One\n2. Two\n")]
    [InlineData("<table><tr><td>Rope</td><td>$24</td></tr><tr><td>Fender</td><td></td></tr><tr><td>Total</td><td>$24</td></tr></table>", "Rope  $24\nFender\nTotal  $24\n")]
    [InlineData("<table><tr><td><p>Left</p></td><td><p>Right</p></td></tr></table>", "Left\n\nRight\n")]
    [InlineData("<div style=\"display:none\">Preview</div><p>Body</p>", "Body\n")]
    [InlineData("<a href=\"https://a.example\"><img src=\"https://a.example/x.png\" alt=\"Shop\"></a>", "Shop (https://a.example)\n")]
    public void The_text_part_says_what_the_markup_does(string body, string text) => Assert.Equal(text, Run("", body).Email.Text);

    [Theory]
    [InlineData("<p class=\"none\">x</p>", "class=\"none\"")]
    [InlineData("<img src=\"https://a.example/x.png\">", "no alt")]
    [InlineData("<img src=\"https://a.example/x.svg?v=1\" alt=\"\">", "an SVG")]
    [InlineData("<img src=\"data:image/png;base64,AAAA\" alt=\"\">", "a data: URL")]
    public void What_the_build_could_not_see_is_found_in_the_render(string body, string finding)
    {
        var found = Assert.Single(Run("", body).Findings);
        Assert.Contains(finding, found);
        Assert.Contains("Fix:", found);
    }

    [Fact]
    public void A_clean_email_has_no_findings() =>
        Assert.Empty(Run(".a { color: red }", "<p class=\"a\">x</p><img src=\"https://a.example/x.png\" alt=\"\">").Findings);

    [Fact]
    public void What_gmail_cuts_is_found()
    {
        Assert.Contains("clips", Assert.Single(Run("", $"<p>{new string('x', 103 * 1024)}</p>").Findings));
        var rules = string.Concat(Enumerable.Range(0, 200).Select(i => $".c{i} {{ font-family: Harbor{i}, sans-serif }}"));
        var body = string.Concat(Enumerable.Range(0, 200).Select(i => $"<p class=\"c{i}\">x</p>"));
        Assert.Contains("drops them all", Assert.Single(Run($"{string.Concat(Enumerable.Range(0, 200).Select(i => $".c{i} {{ }}"))} @media (max-width: 600px) {{ {rules} }}", body).Findings));
    }

    [Theory]
    [InlineData("", "Subject", "no document")]
    [InlineData("<html></html>", " ", "Subject is empty")]
    public void An_email_that_is_not_one_refuses_to_render(string html, string subject, string why) =>
        Assert.Contains(why, Assert.Throws<EmailRenderException>(() => EmailPipeline.Run("Test", subject, html, [], new())).Message);
}
