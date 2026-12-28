# Mailboat

Emails as Razor components, checked by the build.

- **Templates are components**, typed by their model, previewed live with `dotnet mailboat dev`.
- **You author with CSS.** Plain `.css` files and `.razor.css` beside a component, with classes, variables, `:hover`,
  media queries and dark mode. It's inlined as the email renders.
- **The build knows mail clients.** Flex in Outlook, an SVG in Gmail, a class nothing defines: each is an error that says
  its fix.
- **It only renders.** You get a subject, HTML and plain text, and send them with whatever you send with.

.NET 10. No Node, no headless browser.

## Start

```sh
dotnet new tool-manifest   # once per repository
dotnet tool install Mailboat.Cli
dotnet mailboat new src/YourApp.Emails
dotnet mailboat dev --project src/YourApp.Emails
```

`new` writes a Razor class library that references `Mailboat`, with one email in it. Templates live in a project of their
own ([why](https://github.com/rkingon/mailboat/blob/main/docs/rules.md#mail009)); the app references that project.

## A template

```razor
@inherits EmailTemplate<Welcome, WelcomeModel>

<EmailDocument Preview="Confirm your address to get started" class="page">
    <Container>
        <Section class="card">
            <Heading>Welcome, @Model.Name</Heading>
            <Paragraph>Confirm your address and you're ready to go.</Paragraph>
            <Button Href="@Model.ConfirmUrl" class="action">Confirm your address</Button>
        </Section>
    </Container>
</EmailDocument>

@code {
    public override string Subject => $"Welcome, {Model.Name}";

    public override IEnumerable<EmailSample<WelcomeModel>> Samples() =>
    [
        new("Ada", new("Ada", "https://app.example/confirm")),
    ];
}
```

A template has a subject and at least one sample, or it doesn't compile. Samples are what `dev` previews, `check` renders
and tests snapshot.

```csharp
services.AddMailboat(o => o.BaseUrl = new Uri("https://app.example/"));

RenderedEmail email = await renderer.RenderAsync(Welcome.For(new WelcomeModel("Ada", url)), cancellationToken: ct);
// email.Subject, email.Html, email.Text
```

`renderer` is an `IEmailRenderer`. Without a container, `new EmailRenderer(options)` is the same thing. A relative `Href` or
`Src` resolves against `BaseUrl`; with none set it's refused, since an inbox has no page to be relative to.

## CSS

Every `.css` file in the project is shared by all its emails. A `Card.razor.css` comes with the emails that use `Card`.

```css
:root { --brand: #1d4ed8; --paper: #ffffff; }

@media (prefers-color-scheme: dark) { :root { --paper: #1f2937; } }

.card { padding: 32px; background-color: var(--paper); }
.action { background-color: var(--brand); }
.action:hover { background-color: #1e40af; }
@media (max-width: 600px) { .card { padding: 20px; } }
```

Rules are written on each element by the cascade you know: importance, specificity, order. What can't be (media
queries, states, fonts) goes in one small style block, only the parts the email uses. Variables become their values, so a
dark `--paper` changes every rule that reads it, and `rem` becomes pixels. An email says it supports dark mode only when
its CSS does.

The variables are also your theme. Set them for every email with `MailboatOptions.Theme`, or for one, such as a tenant's,
with `RenderAsync(email, theme: new Dictionary<string, string> { ["--brand"] = tenant.Colour })`.

Where two media queries hold at once and set the same property, the later one in the source wins, whatever their
selectors' specificity.

## Primitives

| | |
|---|---|
| `EmailDocument` | The document, its head, and the inbox's `Preview` line |
| `Container` | The centred column, 600 pixels unless `Width` says otherwise |
| `Section` | A full-width block |
| `Row`, `Column` | Side by side; `<Row Stack>` puts them one above another on a phone |
| `Heading`, `Paragraph`, `Anchor`, `Image`, `Divider` | What they say |
| `Button` | A link with a background, padding and margin that hold in Outlook |
| `Spacer` | Vertical space that holds everywhere |
| `MsoOnly`, `NotMso` | For Outlook on Windows alone, and for everything else |

Each takes `class` and `style`. Your own are components like any other: compose these, or write the table yourself. HTML
elements work too, inlined and checked the same.

## The tool

| | |
|---|---|
| `dotnet mailboat dev` | Every template and sample in the browser, at phone width, in dark mode, as text and source, with its model to edit in a form, rebuilt as you save |
| `dotnet mailboat check` | Renders every sample and fails on what a client would break: for CI |
| `dotnet mailboat export` | Writes them as `.html` and `.txt`, to send to a real client or a testing service |
| `dotnet mailboat explain MAIL002` | Why a rule exists and the shape it wants |

## Tests

`Mailboat.Testing` works with any test framework:

```csharp
public static TheoryData<SampleEmail> Emails => [.. EmailSamples.In(typeof(Welcome).Assembly)];

[Theory, MemberData(nameof(Emails))]
public Task Emails_are_as_accepted(SampleEmail email) => EmailSnapshot.VerifyAsync(email);
```

`MAILBOAT_ACCEPT=1 dotnet test` writes the snapshots beside the test. Read them in the diff.

## With Levee

Mailboat references nothing of [Levee](https://github.com/rkingon/levee)'s and needs nothing from it. In a Levee app the
templates project's role is `Infrastructure`, and the adapter behind the app's own mail port renders: the application says
who is told what, and never sees HTML.

## What it doesn't do

- **Send.** Your provider's SDK takes the subject, HTML and text.
- **Prove a client's rendering.** The rules come from [caniemail.com](https://www.caniemail.com), and `dev` is a browser.
  Before a new layout goes out, `export` it and open it in the clients you care about, Outlook on Windows first.
- **Tailwind.** The CSS is yours.

[The rules](https://github.com/rkingon/mailboat/blob/main/docs/rules.md) · [Decisions](https://github.com/rkingon/mailboat/tree/main/docs/decisions) · [Changelog](https://github.com/rkingon/mailboat/blob/main/CHANGELOG.md)
