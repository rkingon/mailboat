using System.Globalization;
using Mailboat.Rendering;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Mailboat;

/// <summary>
/// The email's document: its head as mail clients need it, the inbox's preview line, and a body. <c>class</c> styles the
/// cell around its content, since some clients drop the body element; its background is the body's too.
/// </summary>
public sealed class EmailDocument : EmailContainerComponent
{
    // Pushes what follows out of the inbox's preview: enough to fill the line, of characters no client shows or counts as text.
    private static readonly string Filler = string.Concat(Enumerable.Repeat("\u00A0\u200C", 100));

    /// <summary>The line an inbox shows after the subject; without one it shows the email's first words.</summary>
    [Parameter] public string? Preview { get; set; }

    [Parameter] public string Lang { get; set; } = "en";

    /// <summary>The text's direction: <c>ltr</c> or <c>rtl</c>.</summary>
    [Parameter] public string Dir { get; set; } = "ltr";

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.OpenElement(0, "html");
        builder.AddAttribute(1, "lang", Lang);
        builder.AddAttribute(2, "dir", Dir);
        builder.AddAttribute(3, "xmlns:v", "urn:schemas-microsoft-com:vml");
        builder.AddAttribute(4, "xmlns:o", "urn:schemas-microsoft-com:office:office");
        // Without the 96 DPI setting, Outlook on a scaled Windows display draws images at the wrong size.
        builder.AddMarkupContent(5, """
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><meta name="x-apple-disable-message-reformatting"><meta name="format-detection" content="telephone=no, date=no, address=no, email=no, url=no"><meta name="color-scheme" content="light dark"><meta name="supported-color-schemes" content="light dark"><!--[if mso]><xml><o:OfficeDocumentSettings><o:AllowPNG/><o:PixelsPerInch>96</o:PixelsPerInch></o:OfficeDocumentSettings></xml><![endif]--></head>
            """);
        builder.OpenElement(6, "body");
        builder.AddAttribute(7, "class", "mailboat-body");
        if (!string.IsNullOrEmpty(Preview))
        {
            builder.OpenElement(10, "div");
            builder.AddAttribute(11, "style", "display:none;max-height:0;overflow:hidden;mso-hide:all");
            builder.AddContent(12, Preview);
            builder.AddContent(13, Filler);
            builder.CloseElement();
        }
        OpenTable(builder, 15);
        builder.OpenElement(22, "tr");
        builder.OpenElement(23, "td");
        builder.AddAttribute(24, EmailPipeline.Marker, "page");
        Author(builder, 25);
        builder.AddContent(28, ChildContent);
        builder.CloseElement();
        builder.CloseElement();
        builder.CloseElement();
        builder.CloseElement();
        builder.CloseElement();
    }
}

/// <summary>
/// The email's column, centred and at most <see cref="Width"/> wide. <c>class</c> styles its cell, so padding and a
/// background hold in Outlook.
/// </summary>
public sealed class Container : EmailContainerComponent
{
    /// <summary>In pixels; 600 fits every client's reading pane.</summary>
    [Parameter] public int Width { get; set; } = 600;

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var width = Width.ToString(CultureInfo.InvariantCulture);
        // Outlook on Windows ignores max-width, so it's given a table of the width itself.
        builder.AddMarkupContent(0, $"<!--[if mso]><table role=\"presentation\" align=\"center\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"{width}\"><tr><td><![endif]-->");
        OpenTable(builder, 1, align: "center");
        builder.AddAttribute(8, "style", $"max-width:{width}px;margin:0 auto");
        builder.OpenElement(9, "tr");
        builder.OpenElement(10, "td");
        Author(builder, 11);
        builder.AddContent(14, ChildContent);
        builder.CloseElement();
        builder.CloseElement();
        builder.CloseElement();
        builder.AddMarkupContent(15, "<!--[if mso]></td></tr></table><![endif]-->");
    }
}

/// <summary>A full-width block. <c>class</c> styles its cell, so padding and a background hold in Outlook; space between two is a <see cref="Spacer"/>.</summary>
public sealed class Section : EmailContainerComponent
{
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        OpenTable(builder, 0);
        builder.OpenElement(7, "tr");
        builder.OpenElement(8, "td");
        Author(builder, 9);
        builder.AddContent(12, ChildContent);
        builder.CloseElement();
        builder.CloseElement();
        builder.CloseElement();
    }
}

/// <summary>Columns side by side: its content is <see cref="Column"/>s alone.</summary>
public sealed class Row : EmailContainerComponent
{
    /// <summary>Its columns one above another on a screen narrower than 600 pixels, where the client reads media queries.</summary>
    [Parameter] public bool Stack { get; set; }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        OpenTable(builder, 0);
        Author(builder, 7);
        builder.OpenElement(10, "tr");
        builder.OpenComponent<CascadingValue<Row>>(11);
        builder.AddComponentParameter(12, "Value", this);
        builder.AddComponentParameter(13, "ChildContent", ChildContent);
        builder.CloseComponent();
        builder.CloseElement();
        builder.CloseElement();
    }
}

/// <summary>One of a <see cref="Row"/>'s columns, a table cell: <c>class</c> styles it.</summary>
public sealed class Column : EmailContainerComponent
{
    /// <summary>Its share of the row: <c>50%</c>, or pixels, <c>120</c>.</summary>
    [Parameter] public string? Width { get; set; }

    /// <summary><c>top</c>, <c>middle</c> or <c>bottom</c>.</summary>
    [Parameter] public string VerticalAlign { get; set; } = "top";

    [CascadingParameter] private Row? Row { get; set; }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (Row is null)
        {
            throw new EmailRenderException("A <Column> is outside a <Row>, a table cell with no row, which mail clients lay out each their own way. Fix: <Row><Column>...</Column></Row>.");
        }
        builder.OpenElement(0, "td");
        builder.AddAttribute(1, "width", Width);
        builder.AddAttribute(2, "valign", VerticalAlign);
        Author(builder, 3, Row.Stack ? "mailboat-stack" : null);
        builder.AddContent(6, ChildContent);
        builder.CloseElement();
    }
}

/// <summary>Space down the page, held in every client, where a margin on a table isn't.</summary>
public sealed class Spacer : ComponentBase
{
    /// <summary>In pixels.</summary>
    [Parameter, EditorRequired] public int Height { get; set; }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var height = Height.ToString(CultureInfo.InvariantCulture);
        builder.AddMarkupContent(0, $"<table role=\"presentation\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\"><tr><td height=\"{height}\" style=\"height:{height}px;font-size:{height}px;line-height:{height}px;mso-line-height-rule:exactly\">&nbsp;</td></tr></table>");
    }
}
