namespace Mailboat.Rendering;

/// <summary>A rendered email and its findings: what only the rendered markup shows, which <c>dotnet mailboat check</c> fails on.</summary>
internal sealed record InspectedEmail(RenderedEmail Email, IReadOnlyList<string> Findings);
