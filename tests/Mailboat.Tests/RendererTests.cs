using Mailboat.Sample;
using Mailboat.Testing;
using Mailboat.Tests.Emails;
using Mailboat.Tests.Emails.Billing;
using Microsoft.Extensions.DependencyInjection;

namespace Mailboat.Tests;

public sealed class RendererTests
{
    private static readonly MailboatOptions Options = new() { BaseUrl = new Uri("https://app.example/") };

    public static TheoryData<SampleEmail> Sent => [.. EmailSamples.In(typeof(Welcome).Assembly)];

    [Theory, MemberData(nameof(Sent))]
    public Task The_samples_are_as_they_were_accepted(SampleEmail sample) => EmailSnapshot.VerifyAsync(sample);

    [Fact]
    public async Task A_component_brings_its_own_sheet_and_not_its_namesakes()
    {
        var renderer = new EmailRenderer(Options);
        var plain = await renderer.RenderAsync(Plain.For("one"));
        var invoice = await renderer.RenderAsync(Invoice.For("one"));

        Assert.Contains("padding:1px", plain.Html);
        Assert.DoesNotContain("padding:2px", plain.Html);
        Assert.Contains("padding:2px", invoice.Html);
        Assert.DoesNotContain("padding:1px", invoice.Html);
    }

    [Fact]
    public async Task A_component_whose_namespace_is_its_own_brings_its_sheet() =>
        Assert.Contains("padding:3px", (await new EmailRenderer(Options).RenderAsync(Invoice.For("one"))).Html);

    [Fact]
    public async Task A_paragraph_directly_inside_an_if_keeps_its_element_and_class() =>
        Assert.Matches("<p style=\"[^\"]*color:#111111[^\"]*\">one</p>", (await new EmailRenderer(Options).RenderAsync(Invoice.For("one"))).Html);

    [Fact]
    public async Task Emails_rendered_at_once_keep_their_own_sheets()
    {
        var renderer = new EmailRenderer(Options);
        var sent = await Task.WhenAll(Enumerable.Range(0, 40).Select(i => i % 2 == 0 ? renderer.RenderAsync(Plain.For("x")) : renderer.RenderAsync(Invoice.For("x"))));

        Assert.All(sent.Where((_, i) => i % 2 == 0), e => Assert.DoesNotContain("padding:2px", e.Html));
        Assert.All(sent.Where((_, i) => i % 2 == 1), e => Assert.DoesNotContain("padding:1px", e.Html));
    }

    [Fact]
    public async Task What_a_template_loads_first_is_in_its_markup_and_its_subject()
    {
        var email = await new EmailRenderer(Options).RenderAsync(Loaded.For("Ada"));

        Assert.Equal("For Ada", email.Subject);
        Assert.Contains(">Ada</p>", email.Html);
        Assert.DoesNotContain("Waiting", email.Html);
    }

    [Fact]
    public async Task A_line_break_in_a_subject_is_a_space() =>
        Assert.Equal("Invoice Bcc: someone@example.com", (await new EmailRenderer(Options).RenderAsync(Invoice.For("one"))).Subject);

    [Fact]
    public async Task A_theme_changes_one_email_and_not_the_next()
    {
        var renderer = new EmailRenderer(Options);
        var themed = await renderer.RenderAsync(Plain.For("one"), new Dictionary<string, string> { ["--ink"] = "#222222" });

        Assert.Contains("color:#222222", themed.Html);
        Assert.Contains("color:#111111", (await renderer.RenderAsync(Plain.For("one"))).Html);
    }

    [Theory]
    [InlineData("--unknown", "#222222", "no stylesheet of this email declares")]
    [InlineData("--ink", "red;} </style><script>", "isn't one CSS value")]
    public async Task A_theme_that_is_not_the_sheets_is_refused(string name, string value, string why)
    {
        var refused = await Assert.ThrowsAsync<EmailRenderException>(() => new EmailRenderer(Options).RenderAsync(Plain.For("one"), new Dictionary<string, string> { [name] = value }));
        Assert.Contains(why, refused.Message);
        Assert.Contains("Fix:", refused.Message);
    }

    [Fact]
    public async Task A_template_gets_its_services_from_the_apps_container()
    {
        await using var app = new ServiceCollection().AddScoped<Greeter>().AddMailboat(o => o.BaseUrl = Options.BaseUrl).BuildServiceProvider(validateScopes: true);

        Assert.Contains("Ahoy, Ada", (await app.GetRequiredService<IEmailRenderer>().RenderAsync(Injected.For("Ada"))).Html);
    }

    [Fact]
    public void A_base_url_that_is_not_absolute_is_refused() =>
        Assert.Contains("Fix:", Assert.Throws<ArgumentException>(() => new EmailRenderer(new() { BaseUrl = new Uri("/app", UriKind.Relative) })).Message);
}
