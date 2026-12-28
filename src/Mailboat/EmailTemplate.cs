using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components;

namespace Mailboat;

/// <summary>
/// An email: <c>@inherits EmailTemplate&lt;Welcome, WelcomeModel&gt;</c> in <c>Welcome.razor</c>, its markup an
/// <see cref="EmailDocument"/>. Sent as <c>renderer.RenderAsync(Welcome.For(model), ct)</c>.
/// </summary>
/// <typeparam name="TTemplate">The template itself, so <see cref="For"/> is its own.</typeparam>
/// <typeparam name="TModel">What the email says, as data.</typeparam>
public abstract class EmailTemplate<TTemplate, TModel> : ComponentBase, IEmailTemplate
    where TTemplate : EmailTemplate<TTemplate, TModel>
{
    /// <summary>What this email says. Set by the renderer; never read by <see cref="Samples"/>, which runs without one.</summary>
    [Parameter, EditorRequired] public TModel Model { get; set; } = default!;

    /// <summary>The subject line, read once the markup has rendered. A line break in it becomes a space.</summary>
    public abstract string Subject { get; }

    /// <summary>Models to preview and test with: at least one, and one for each way the email can look.</summary>
    public abstract IEnumerable<EmailSample<TModel>> Samples();

    /// <summary>This email with its model, ready to render.</summary>
    [SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "Called on the template, which isn't generic: Welcome.For(model).")]
    public static Email For(TModel model) => new(typeof(TTemplate), model);

    Type IEmailTemplate.ModelType => typeof(TModel);

    IEnumerable<(string Name, Email Email)> IEmailTemplate.SampleEmails() => Samples().Select(s => (s.Name, For(s.Model)));
}

/// <summary>A model an email is previewed and tested with.</summary>
/// <param name="Name">What it shows: <c>"Past due"</c>.</param>
public sealed record EmailSample<TModel>(string Name, TModel Model);

/// <summary>A template with its model, from the template's own <c>For</c>.</summary>
public sealed class Email
{
    internal Email(Type template, object? model) => (Template, Model) = (template, model);

    internal Type Template { get; }

    internal object? Model { get; }
}

/// <summary>An email as it's sent.</summary>
public sealed record RenderedEmail(string Subject, string Html, string Text);

/// <summary>What the renderer reads of a template without its type parameters.</summary>
internal interface IEmailTemplate
{
    string Subject { get; }

    Type ModelType { get; }

    IEnumerable<(string Name, Email Email)> SampleEmails();
}
