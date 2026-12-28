using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;

namespace Mailboat.Analyzers;

/// <summary>
/// A .razor file's component by its full name, as Razor makes it: a generator can't see what Razor generates. Its own
/// <c>@namespace</c>, else the nearest <c>_Imports.razor</c>'s with the folders below it, else the root namespace and its folders.
/// </summary>
internal static class RazorComponent
{
    private static readonly Regex Namespace = new(@"^[ \t]*@namespace\s+(?<ns>[\w.]+)", RegexOptions.Multiline | RegexOptions.Compiled);

    /// <param name="path">From the project's folder, with '/'.</param>
    /// <param name="namespaces">Each .razor file's <see cref="Declared"/> by its path; those that declare none may be left out.</param>
    public static string FullName(string path, IReadOnlyDictionary<string, string> namespaces, string root)
    {
        var folders = path.Split('/');
        var name = Sanitized(Path.GetFileNameWithoutExtension(folders[folders.Length - 1]));
        folders = [.. folders.Take(folders.Length - 1)];
        if (namespaces.TryGetValue(path, out var own))
        {
            return $"{own}.{name}";
        }
        for (var depth = folders.Length; depth >= 0; depth--)
        {
            if (namespaces.TryGetValue(string.Concat(folders.Take(depth).Select(f => f + "/")) + "_Imports.razor", out var imported))
            {
                return string.Join(".", [imported, .. folders.Skip(depth).Select(Sanitized), name]);
            }
        }
        return string.Join(".", [.. root.Split('.').Where(p => p.Length > 0).Select(Sanitized), .. folders.Select(Sanitized), name]);
    }

    /// <summary>The namespace a .razor file declares, or null.</summary>
    public static string? Declared(string text) => Namespace.Match(RazorMarkup.Masked(text)) is { Success: true } match ? match.Groups["ns"].Value : null;

    /// <summary>The path from the project's folder, with '/'; a file outside it keeps its own.</summary>
    public static string Relative(string path, string project)
    {
        path = path.Replace('\\', '/');
        project = project.Replace('\\', '/').TrimEnd('/') + "/";
        return project.Length > 1 && path.StartsWith(project, StringComparison.OrdinalIgnoreCase) ? path.Substring(project.Length) : path;
    }

    private static string Sanitized(string name)
    {
        var builder = new StringBuilder(name.Length + 1);
        foreach (var c in name)
        {
            builder.Append(SyntaxFacts.IsIdentifierPartCharacter(c) ? c : '_');
        }
        if (builder.Length == 0 || !SyntaxFacts.IsIdentifierStartCharacter(builder[0]))
        {
            builder.Insert(0, '_');
        }
        return builder.ToString();
    }
}
