using Microsoft.CodeAnalysis;

namespace Mailboat.Analyzers;

/// <summary>Every rule: what's wrong, then <c>Fix:</c> and the shape to write. Its section in docs/rules.md has why.</summary>
internal static class Rules
{
    public static readonly DiagnosticDescriptor ClassUndefined = Rule("MAIL001", "A class is defined in CSS the email carries",
        "class '{0}' is in no stylesheet this file's emails carry{1}, so it does nothing. Fix: define .{0} {{ <property>: <value>; }} in {2} or in a shared .css file of the project, or remove it.");

    public static readonly DiagnosticDescriptor Unsupported = Rule("MAIL002", "Layout holds in every client",
        "'{0}' {1}. Fix: {2}.");

    public static readonly DiagnosticDescriptor VariableUndefined = Rule("MAIL003", "A variable has a value everywhere",
        "{0}. Fix: {1}.");

    public static readonly DiagnosticDescriptor ImageAlt = Rule("MAIL004", "An image says what it shows",
        "<{0}> has no {1}, which is all a client that blocks images shows. Fix: {1}=\"<what it says>\", or {1}=\"\" for decoration.");

    public static readonly DiagnosticDescriptor Dropped = Rule("MAIL005", "Nothing a client strips",
        "{0}, which mail clients strip. Fix: {1}.");

    public static readonly DiagnosticDescriptor ImageSource = Rule("MAIL006", "An image is a hosted PNG, JPEG or GIF",
        "The image is {0}, which Gmail and Outlook on Windows don't show. Fix: a PNG, JPEG or GIF served over https, or from wwwroot by a path MailboatOptions.BaseUrl completes.");

    public static readonly DiagnosticDescriptor CellMargin = Rule("MAIL007", "No margin on a table cell",
        "<{0}> draws a table cell, which takes no margin, and {1} sets '{2}'. Fix: padding inside it, or <Spacer Height=\"<pixels>\" /> between two.");

    public static readonly DiagnosticDescriptor Uncarried = Rule("MAIL008", "CSS that can be inlined",
        "{0}, so it can't be inlined. Fix: {1}.");

    public static readonly DiagnosticDescriptor WebProject = Rule("MAIL009", "Templates live in a project of their own",
        "{0} is an email template in a Web SDK project, whose .razor.css files are its pages', so no email CSS is read there. Fix: move it to a Microsoft.NET.Sdk.Razor project the web project references: dotnet mailboat new <YourApp>.Emails.");

    private static DiagnosticDescriptor Rule(string id, string title, string message) =>
        new(id, title, $"{message} (dotnet mailboat explain {id})", "Mailboat", DiagnosticSeverity.Error, isEnabledByDefault: true,
            helpLinkUri: $"https://github.com/rkingon/mailboat/blob/main/docs/rules.md#{id.ToLowerInvariant()}");
}
