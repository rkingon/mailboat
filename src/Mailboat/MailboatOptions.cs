namespace Mailboat;

/// <summary>How emails render.</summary>
public sealed class MailboatOptions
{
    /// <summary>
    /// Where the app's links and images live, absolute (<c>https://app.example/</c>): a relative <c>href</c> or <c>src</c> in a
    /// template resolves against it. An email has no page to be relative to, so without it a relative URL refuses to render.
    /// </summary>
    public Uri? BaseUrl { get; set; }

    /// <summary>
    /// Values for the stylesheets' variables, over the ones <c>:root</c> gives them (<c>["--brand"] = "#0f766e"</c>): a tenant's
    /// brand. Each names a variable <c>:root</c> declares.
    /// </summary>
    public IReadOnlyDictionary<string, string> Theme { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

    internal MailboatOptions With(IReadOnlyDictionary<string, string>? theme)
    {
        if (theme is null)
        {
            return this;
        }
        var merged = new Dictionary<string, string>(Theme, StringComparer.Ordinal);
        foreach (var (name, value) in theme)
        {
            merged[name] = value;
        }
        return new() { BaseUrl = BaseUrl, Theme = merged };
    }
}

/// <summary>An email that can't be sent as it's written: what's wrong, then <c>Fix:</c>.</summary>
public sealed class EmailRenderException : Exception
{
    public EmailRenderException()
    {
    }

    public EmailRenderException(string message) : base(message)
    {
    }

    public EmailRenderException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
