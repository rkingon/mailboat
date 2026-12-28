using System.Globalization;
using Mailboat.Preview;

namespace Mailboat.Cli;

/// <summary>The commands that render every sample once.</summary>
internal static class Samples
{
    // For a relative URL to resolve against where the app's own BaseUrl isn't known: reserved, so no link in it leads anywhere.
    private const string NoApp = "https://app.example/";

    public static Task<int> CheckAsync(Options options, CancellationToken cancellationToken) => EachAsync(options, NoApp, (_, _, _) => { }, cancellationToken);

    public static async Task<int> ExportAsync(Options options, CancellationToken cancellationToken)
    {
        var output = Path.GetFullPath(options["output"] ?? "emails");
        var baseUrl = options["base-url"] ?? NoApp;
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var url) || url.Scheme is not ("https" or "http"))
        {
            throw new CliException($"--base-url is '{baseUrl}'. Fix: where the app's links live, https://<your-app>/.");
        }
        var exit = await EachAsync(options, baseUrl, (template, sample, email) =>
        {
            var folder = Path.Combine(output, FileName(template.FullName));
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, FileName(sample) + ".html"), email.Html);
            File.WriteAllText(Path.Combine(folder, FileName(sample) + ".txt"), email.Text);
        }, cancellationToken);
        Console.WriteLine($"Written to {output}");
        return exit;
    }

    private static async Task<int> EachAsync(Options options, string baseUrl, Action<PreviewTemplate, string, PreviewEmail> each, CancellationToken cancellationToken)
    {
        var project = ProjectBuild.Find(options["project"]);
        var temporary = Directory.CreateTempSubdirectory("mailboat-");
        try
        {
            var build = await ProjectBuild.RunAsync(project, Path.Combine(temporary.FullName, "preview.txt"), cancellationToken);
            if (build.Preview is null)
            {
                throw new CliException(string.Join('\n', build.Errors));
            }
            using var worker = await Worker.StartAsync(build.Preview, cancellationToken);
            if (worker.Templates.Count == 0)
            {
                throw new CliException($"{Path.GetFileName(project)} has no templates. Fix: a .razor file with @inherits EmailTemplate<<YourEmail>, <YourModel>>.");
            }
            var failed = 0;
            foreach (var template in worker.Templates)
            {
                if (template.Problem is not null)
                {
                    failed++;
                    Console.WriteLine($"{template.Name}: failed\n  {template.Problem}");
                }
                foreach (var sample in template.Samples)
                {
                    IReadOnlyList<string> findings;
                    var size = "";
                    try
                    {
                        var email = await worker.RenderAsync(template.FullName, sample, baseUrl, cancellationToken);
                        each(template, sample, email);
                        findings = email.Findings;
                        size = $", {(email.Bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture)} KB";
                    }
                    catch (CliException e)
                    {
                        findings = [e.Message];
                    }
                    failed += findings.Count > 0 ? 1 : 0;
                    Console.WriteLine($"{template.Name} / {sample}: {(findings.Count > 0 ? "failed" : "ok")}{size}");
                    foreach (var finding in findings)
                    {
                        Console.WriteLine($"  {finding}");
                    }
                }
            }
            return failed > 0 ? 1 : 0;
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    internal static string FileName(string name) => string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '-')).Trim('.', '-');
}
