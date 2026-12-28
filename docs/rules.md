# Mailboat's rules

Every rule is an error in the project that has the templates. Each section is what `dotnet mailboat explain <id>` prints:
why the rule exists, the shape it refuses, and the shape to write instead.

They read what's written: a class or a URL that C# decides is checked as the email renders, by `dotnet mailboat dev`,
`dotnet mailboat check` and `EmailSnapshot`. What clients support is [caniemail.com](https://www.caniemail.com)'s.

## MAIL001: A class is defined in CSS the email carries

A class no stylesheet defines styles nothing, and nothing says so: the email just looks wrong. What an email carries is
every shared `.css` file of the project, those of a referenced templates project whose components it uses, and the
`.razor.css` of each component in it. So a component rests on its own `.razor.css` and the shared files, never on another
component's, which isn't there when that component isn't.

```razor
<!-- Wrong: .card is in Receipt.razor.css, and this is Welcome.razor -->
<Section class="card">...</Section>
```

```css
/* Right: a class several components use is in a shared file, emails.css */
.card { padding: 32px; }
```

A component's `.razor.css` isn't scoped to its own elements, unlike Blazor's: while the component is in an email, its
rules reach the whole email.

## MAIL002: Layout holds in every client

Outlook on Windows lays out with Word's engine, and Gmail drops what it doesn't know. A layout made of flex, grid,
floats or positions falls apart there, a length in `calc()` or `vw` takes its whole declaration with it, and so does a
colour in `rgba()`, `hsl()` or anything newer.

```razor
<!-- Wrong -->
<div style="display: flex; gap: 16px"><div>Rope</div><div>$24.50</div></div>

<!-- Right -->
<Row>
    <Column>Rope</Column>
    <Column Width="96">$24.50</Column>
</Row>
```

Only what an email can't do without is refused. What looks plainer in a client that ignores it is yours to use:
`border-radius`, `box-shadow`, `max-width`, a gradient over a `background-color`. So is anything inside `@media`, which
the clients this rule is about don't read. `rem` is fine too: it's written as the pixels it comes to.

## MAIL003: A variable has a value everywhere

Mail clients read no `var()`, so Mailboat writes each variable's value as the email renders, and one with no value has
nothing to write. Variables are read from `:root` alone, and each has its value outside any media query; one inside
`prefers-color-scheme: dark` then changes it there.

```css
/* Wrong: only dark clients have a value, and .card's is never read */
@media (prefers-color-scheme: dark) { :root { --paper: #1f2937; } }
.card { --ink: #111827; background-color: var(--paper); }

/* Right */
:root { --paper: #ffffff; --ink: #111827; }
@media (prefers-color-scheme: dark) { :root { --paper: #1f2937; } }
.card { background-color: var(--paper); }
```

A variable is also what a theme sets (`MailboatOptions.Theme`, or `RenderAsync`'s `theme`), by the name `:root` gives it.

## MAIL004: An image says what it shows

Outlook and many companies' mail block images until the reader asks for them. The `alt` is what's there meanwhile, and
all a screen reader has.

```razor
<!-- Wrong -->
<Image Src="/logo.png" Width="96" />

<!-- Right -->
<Image Src="/logo.png" Alt="Harbor" Width="96" />
<Image Src="/wave.png" Alt="" Width="600" />
```

An empty `Alt` says the image is decoration, which a screen reader then skips.

## MAIL005: Nothing a client strips

Mail clients run no code and take no input: they strip scripts, frames and form controls, and an event handler needs a
page that's still running. What's left behind is a button that does nothing.

```razor
<!-- Wrong -->
<button @onclick="Confirm">Confirm</button>

<!-- Right: a link to a page that does it -->
<Button Href="@Model.ConfirmUrl">Confirm</Button>
```

`<style>` and `<link>` are refused too: a `.css` file of the project is what gets inlined. An `<svg>` is a hosted PNG.

## MAIL006: An image is a hosted PNG, JPEG or GIF

Gmail and Outlook on Windows show neither a `data:` URL nor an SVG.

```razor
<!-- Wrong -->
<Image Src="/logo.svg" Alt="Harbor" Width="96" />

<!-- Right: at twice the size it's shown, for sharp screens -->
<Image Src="/logo.png" Alt="Harbor" Width="96" />
```

A path relative to `wwwroot` shows in `dotnet mailboat dev`; in a send, `MailboatOptions.BaseUrl` completes it, so the
file has to be served from there.

## MAIL007: No margin on a table cell

`<Section>`, `<Container>`, `<Column>` and `<EmailDocument>` put their `class` on a table cell, since that's where a
background and padding hold in Outlook. A cell takes no margin, in any client.

```razor
<!-- Wrong: .card { margin-bottom: 24px; } -->
<Section class="card">...</Section>
<Section class="card">...</Section>

<!-- Right -->
<Section class="card">...</Section>
<Spacer Height="24" />
<Section class="card">...</Section>
```

## MAIL008: CSS that can be inlined

Inlining writes a rule's declarations on the elements it matches. A pseudo-element has no element, nesting and
`@supports` aren't read by the clients that matter, `@import` loads a file the email doesn't have, and a selector that
depends on what the reader is doing to another element can't be answered as the email is sent.

```css
/* Wrong */
.price::before { content: "$"; }
.card { .title { color: #111827; } }
.card:hover .title { color: #0f766e; }

/* Right: the "$" in the markup, and */
.card .title { color: #111827; }
.title:hover { color: #0f766e; }
```

`@media`, `@font-face` and a state on the element itself (`.action:hover`) can't be inlined either, but do reach the
clients that read them: they go in one style block in the head.

## MAIL009: Templates live in a project of their own

In a Web SDK project a `.razor.css` file is a page's, isolated by Blazor. An email's is Mailboat's to inline. One project
can't treat the same files both ways, so templates go in a Razor class library the web project references, which is
also what a worker that sends them can reference without the site.

```xml
<!-- YourApp.Emails.csproj -->
<Project Sdk="Microsoft.NET.Sdk.Razor">
  <ItemGroup>
    <PackageReference Include="Mailboat" />
  </ItemGroup>
</Project>
```

`dotnet mailboat new <YourApp>.Emails` writes it. The project that references it keeps its own components, and their
isolation, as they were.
