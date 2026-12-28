# Changelog

## 0.1.0 (2026-12-28)

The first release: write an email as a Razor component and style it with CSS, preview it live in every sample, and let the build refuse what mail clients break on. Mailboat renders the subject, HTML and plain text; you send them with whatever you send with.

### Mailboat
- **Emails as Razor components:** `EmailTemplate<TTemplate, TModel>` with a subject and samples, fourteen primitives, and
  `IEmailRenderer`, which answers the subject, HTML and plain text.
- **CSS, inlined as an email renders:** shared `.css` files and a component's `.razor.css`, with variables, themes, dark
  mode, media queries and states.
- **Nine rules, each an error with its fix:** MAIL001 to MAIL009, for what mail clients break on.

### Mailboat.Cli
- **`dotnet mailboat dev`** previews every template and sample live: phone width, dark mode, text, source, size, and a form
  over the sample's model.
- **`check`, `export`, `new` and `explain`.**

### Mailboat.Testing
- **`EmailSamples` and `EmailSnapshot`:** every sample as a test case, held to an accepted snapshot, in any test framework.
