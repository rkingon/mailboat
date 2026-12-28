using System.Globalization;
using Mailboat.Rendering;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Mailboat;

/// <summary>A heading, <c>h1</c> unless <see cref="Level"/> says otherwise.</summary>
public sealed class Heading : EmailContainerComponent
{
    /// <summary>1 to 6.</summary>
    [Parameter] public int Level { get; set; } = 1;

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.OpenElement(0, $"h{Math.Clamp(Level, 1, 6).ToString(CultureInfo.InvariantCulture)}");
        Author(builder, 1, "mailboat-heading");
        builder.AddContent(4, ChildContent);
        builder.CloseElement();
    }
}

/// <summary>
/// A paragraph. Not named Text: Razor reads a <c>&lt;Text&gt;</c> that opens a code block (<c>@if</c>) as its own
/// <c>&lt;text&gt;</c>, and drops it.
/// </summary>
public sealed class Paragraph : EmailContainerComponent
{
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.OpenElement(0, "p");
        Author(builder, 1, "mailboat-paragraph");
        builder.AddContent(4, ChildContent);
        builder.CloseElement();
    }
}

/// <summary>A link. Not named Link, which Razor reads as HTML's <c>link</c>, an element with no content.</summary>
public sealed class Anchor : EmailContainerComponent
{
    /// <summary>Absolute, or relative to <see cref="MailboatOptions.BaseUrl"/>.</summary>
    [Parameter, EditorRequired] public string Href { get; set; } = "";

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.OpenElement(0, "a");
        builder.AddAttribute(1, "href", Href);
        builder.AddAttribute(2, "target", "_blank");
        Author(builder, 3, "mailboat-anchor");
        builder.AddContent(6, ChildContent);
        builder.CloseElement();
    }
}

/// <summary>
/// A link drawn as a button. <c>class</c> gives its background, colour, padding, corners and the margin around it.
/// Outlook on Windows gets its padding from the cell around it: there its corners are square and its words alone are the
/// link.
/// </summary>
public sealed class Button : EmailContainerComponent
{
    /// <summary>Absolute, or relative to <see cref="MailboatOptions.BaseUrl"/>.</summary>
    [Parameter, EditorRequired] public string Href { get; set; } = "";

    /// <summary><c>left</c>, <c>center</c> or <c>right</c>.</summary>
    [Parameter] public string? Align { get; set; }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        // Aligned by a cell around it: a table with an align of its own floats, and what follows wraps beside it.
        OpenTable(builder, 0);
        builder.OpenElement(7, "tr");
        builder.OpenElement(8, "td");
        builder.AddAttribute(9, "align", Align);
        builder.AddAttribute(10, EmailPipeline.Marker, "button-space");
        OpenTable(builder, 11, width: null);
        builder.OpenElement(18, "tr");
        builder.OpenElement(19, "td");
        // The pipeline gives the cell what Outlook draws a button by, from what the link's own style comes to.
        builder.AddAttribute(20, EmailPipeline.Marker, "button");
        builder.OpenElement(21, "a");
        builder.AddAttribute(22, "href", Href);
        builder.AddAttribute(23, "target", "_blank");
        Author(builder, 24, "mailboat-button");
        builder.AddContent(27, ChildContent);
        builder.CloseElement();
        builder.CloseElement();
        builder.CloseElement();
        builder.CloseElement();
        builder.CloseElement();
        builder.CloseElement();
        builder.CloseElement();
    }
}

/// <summary>An image. Clients that block images show <see cref="Alt"/>, so it's required; <c>Alt=""</c> says it's decoration.</summary>
public sealed class Image : EmailComponent
{
    /// <summary>Absolute, or relative to <see cref="MailboatOptions.BaseUrl"/>.</summary>
    [Parameter, EditorRequired] public string Src { get; set; } = "";

    [Parameter, EditorRequired] public string Alt { get; set; } = null!;

    /// <summary>In pixels, as it's shown: Outlook draws an image at its file's own size without one.</summary>
    [Parameter, EditorRequired] public int Width { get; set; }

    /// <summary>In pixels; its proportions decide where it isn't given.</summary>
    [Parameter] public int? Height { get; set; }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.OpenElement(0, "img");
        builder.AddAttribute(1, "src", Src);
        builder.AddAttribute(2, "alt", Alt);
        builder.AddAttribute(3, "width", Width > 0 ? Width.ToString(CultureInfo.InvariantCulture) : null);
        builder.AddAttribute(4, "height", Height?.ToString(CultureInfo.InvariantCulture));
        Author(builder, 5, "mailboat-image");
        builder.CloseElement();
    }
}

/// <summary>A line across the email.</summary>
public sealed class Divider : EmailComponent
{
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.OpenElement(0, "hr");
        Author(builder, 1, "mailboat-divider");
        builder.CloseElement();
    }
}

/// <summary>What Outlook on Windows alone shows. Its CSS is inlined and its URLs resolved as everywhere else.</summary>
public sealed class MsoOnly : ComponentBase
{
    internal const string Start = "mailboat:mso";
    internal const string End = "/mailboat:mso";

    [Parameter] public RenderFragment? ChildContent { get; set; }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        // Markers, so the content is still elements while the pipeline runs; it makes them the conditional comment last.
        builder.AddMarkupContent(0, $"<!--{Start}-->");
        builder.AddContent(1, ChildContent);
        builder.AddMarkupContent(2, $"<!--{End}-->");
    }
}

/// <summary>What every client but Outlook on Windows shows.</summary>
public sealed class NotMso : ComponentBase
{
    [Parameter] public RenderFragment? ChildContent { get; set; }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddMarkupContent(0, "<!--[if !mso]><!-->");
        builder.AddContent(1, ChildContent);
        builder.AddMarkupContent(2, "<!--<![endif]-->");
    }
}
