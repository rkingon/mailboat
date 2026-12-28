using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Mailboat;

/// <summary>What every primitive takes: classes from the project's CSS, a style of its own, and any other attribute.</summary>
public abstract class EmailComponent : ComponentBase
{
    /// <summary>Classes the project's CSS defines, inlined as the email renders.</summary>
    [Parameter] public string? Class { get; set; }

    /// <summary>Declarations of this element's own, over its classes'.</summary>
    [Parameter] public string? Style { get; set; }

    /// <summary>The element's other attributes (<c>id</c>, <c>title</c>).</summary>
    [Parameter(CaptureUnmatchedValues = true)] public IReadOnlyDictionary<string, object>? AdditionalAttributes { get; set; }

    /// <summary>
    /// The author's classes, style and attributes on the element open now. <paramref name="defaults"/> is a class of Mailboat's
    /// own sheet, which any rule of the project's wins over.
    /// </summary>
    private protected void Author(RenderTreeBuilder builder, int sequence, string? defaults = null)
    {
        builder.AddMultipleAttributes(sequence, AdditionalAttributes);
        builder.AddAttribute(sequence + 1, "class", (defaults, Class) switch
        {
            (null, _) => Class,
            (_, null or "") => defaults,
            _ => $"{defaults} {Class}",
        });
        builder.AddAttribute(sequence + 2, "style", Style);
    }

    /// <summary>Opens a table that only lays out: no gaps, and not a table to a screen reader.</summary>
    private protected static void OpenTable(RenderTreeBuilder builder, int sequence, string? width = "100%", string? align = null)
    {
        builder.OpenElement(sequence, "table");
        builder.AddAttribute(sequence + 1, "role", "presentation");
        builder.AddAttribute(sequence + 2, "border", "0");
        builder.AddAttribute(sequence + 3, "cellpadding", "0");
        builder.AddAttribute(sequence + 4, "cellspacing", "0");
        builder.AddAttribute(sequence + 5, "width", width);
        builder.AddAttribute(sequence + 6, "align", align);
    }
}

/// <summary>A primitive with content.</summary>
public abstract class EmailContainerComponent : EmailComponent
{
    [Parameter] public RenderFragment? ChildContent { get; set; }
}
