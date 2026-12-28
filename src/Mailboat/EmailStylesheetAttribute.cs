using System.ComponentModel;

namespace Mailboat;

/// <summary>A stylesheet of a templates project, written by Mailboat's generator from its <c>.css</c> files.</summary>
/// <param name="path">The file, from the project's folder.</param>
/// <param name="css">Its text.</param>
/// <param name="component">The full name of the component it's beside (<c>Welcome.razor.css</c>); null for a shared one.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class EmailStylesheetAttribute(string path, string css, string? component) : Attribute
{
    public string Path { get; } = path;

    public string Css { get; } = css;

    public string? Component { get; } = component;
}
