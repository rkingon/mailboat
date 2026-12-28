using System.Reflection;
using System.Runtime.CompilerServices;
using Mailboat.Preview;

namespace Mailboat.Testing;

/// <summary>One of a template's samples, as a test case.</summary>
public sealed class SampleEmail
{
    internal SampleEmail(string template, string name, Email email) => (Template, Name, Email) = (template, name, email);

    /// <summary>The template's full name.</summary>
    public string Template { get; }

    /// <summary>The sample's.</summary>
    public string Name { get; }

    public Email Email { get; }

    public override string ToString() => $"{Template}: {Name}";
}

/// <summary>Every email of a templates project, for one test to run over.</summary>
public static class EmailSamples
{
    /// <summary>Every sample of every template in the assembly: <c>EmailSamples.In(typeof(Welcome).Assembly)</c>.</summary>
    public static IReadOnlyList<SampleEmail> In(Assembly templates)
    {
        ArgumentNullException.ThrowIfNull(templates);
        var found = Samples.Templates(templates).SelectMany(t => Samples.Of(t).Select(s => new SampleEmail(t.FullName!, s.Name, s.Email))).ToList();
        return found.Count > 0 ? found
            : throw new EmailTestException($"{templates.GetName().Name} has no templates, so a test over its samples would prove nothing. Fix: the assembly your templates are in, typeof(<YourEmail>).Assembly.");
    }
}

/// <summary>Holds an email to the files it was accepted as.</summary>
public static class EmailSnapshot
{
    private const string Accept = "MAILBOAT_ACCEPT";

    /// <summary>
    /// Renders the sample, fails on what a mail client would break, and compares its subject, HTML and text with
    /// <c>__emails__/&lt;template&gt;/&lt;sample&gt;.html</c> and <c>.txt</c> beside the test. <c>MAILBOAT_ACCEPT=1</c> writes them instead.
    /// </summary>
    /// <param name="options">As the app's own <c>AddMailboat</c> sets them; without a <c>BaseUrl</c>, <c>https://app.example/</c>.</param>
    /// <param name="testFile">The compiler's to fill in.</param>
    public static async Task VerifyAsync(SampleEmail sample, MailboatOptions? options = null, CancellationToken cancellationToken = default, [CallerFilePath] string testFile = "")
    {
        ArgumentNullException.ThrowIfNull(sample);
        var renderer = new EmailRenderer(new MailboatOptions { BaseUrl = options?.BaseUrl ?? new Uri("https://app.example/"), Theme = options?.Theme ?? new Dictionary<string, string>() });
        var (email, findings) = await renderer.InspectAsync(sample.Email, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (findings.Count > 0)
        {
            throw new EmailTestException($"{sample} would break in a mail client:\n{string.Join('\n', findings)}");
        }

        var path = Path.Combine(Folder(testFile), "__emails__", FileName(sample.Template), FileName(sample.Name));
        (string File, string Now)[] parts = [(path + ".html", email.Html + "\n"), (path + ".txt", $"Subject: {email.Subject}\n\n{email.Text}")];
        if (Environment.GetEnvironmentVariable(Accept) is "1" or "true")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            foreach (var (file, now) in parts)
            {
                await File.WriteAllTextAsync(file, now, cancellationToken).ConfigureAwait(false);
            }
            return;
        }
        foreach (var (file, now) in parts)
        {
            if (!File.Exists(file))
            {
                throw new EmailTestException($"{sample} has no snapshot at {file}. Fix: look at it (dotnet mailboat dev), then accept it: {Accept}=1 dotnet test.");
            }
            var accepted = (await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false)).ReplaceLineEndings("\n");
            if (Difference(accepted, now.ReplaceLineEndings("\n")) is { } difference)
            {
                throw new EmailTestException($"{sample} isn't as it was accepted in {file}:\n{difference}\nFix: the template, or, if this is what it should be, accept it: {Accept}=1 dotnet test.");
            }
        }
    }

    /// <summary>Around the first character that differs: an email's HTML is one long line.</summary>
    internal static string? Difference(string accepted, string now)
    {
        if (accepted == now)
        {
            return null;
        }
        var at = accepted.Zip(now).TakeWhile(p => p.First == p.Second).Count();
        return $"  accepted: {Around(accepted)}\n  now:      {Around(now)}";

        string Around(string text)
        {
            var from = Math.Max(0, at - 40);
            var to = Math.Min(text.Length, at + 80);
            return $"{(from > 0 ? "..." : "")}{text[from..to].Replace("\n", "\\n", StringComparison.Ordinal)}{(to < text.Length ? "..." : "")}";
        }
    }

    /// <summary>The test file's folder on this machine: a deterministic build compiles its path as <c>/_/tests/...</c>.</summary>
    private static string Folder(string testFile)
    {
        var folder = Path.GetDirectoryName(testFile)!;
        if (Directory.Exists(folder))
        {
            return folder;
        }
        var parts = folder.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var below = Path.Combine([.. parts.Skip(1)]);
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); at is not null; at = at.Parent)
        {
            if (Directory.Exists(Path.Combine(at.FullName, below)))
            {
                return Path.Combine(at.FullName, below);
            }
        }
        throw new EmailTestException($"The test's folder, {folder}, isn't on this machine, so neither are its snapshots. Fix: run the tests from the checkout they were built in.");
    }

    private static string FileName(string name) => string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '-')).Trim('.', '-');
}

/// <summary>An email that isn't as it should be: what's wrong, then <c>Fix:</c>.</summary>
public sealed class EmailTestException : Exception
{
    public EmailTestException()
    {
    }

    public EmailTestException(string message) : base(message)
    {
    }

    public EmailTestException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
