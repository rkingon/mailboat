using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Mailboat.Cli;

/// <summary>A build of the templates project: what it ran from, or why it didn't build.</summary>
internal sealed record BuildResult(string? Preview, IReadOnlyList<string> Errors, IReadOnlyList<string> Folders);

internal static partial class ProjectBuild
{
    /// <summary>The templates project at <paramref name="given"/>, or the one in or below the folder it names.</summary>
    public static string Find(string? given)
    {
        var from = Path.GetFullPath(given ?? ".");
        if (File.Exists(from))
        {
            return from;
        }
        if (!Directory.Exists(from))
        {
            throw new CliException($"There's nothing at {from}. Fix: --project <path to your templates project>.");
        }
        var projects = Projects(from).Where(p => Reference().IsMatch(File.ReadAllText(p))).ToList();
        return projects switch
        {
            [var one] => one,
            [] => throw new CliException($"No project in or below {from} references Mailboat. Fix: --project <path>, or scaffold one: dotnet mailboat new <YourApp>.Emails."),
            _ when projects.Where(p => Path.GetDirectoryName(p) == from).ToList() is [var here] => here,
            _ => throw new CliException($"Several projects reference Mailboat. Fix: --project <one of them>:\n{string.Join('\n', projects.Select(p => "  " + Path.GetRelativePath(from, p)))}"),
        };
    }

    public static async Task<BuildResult> RunAsync(string project, string preview, CancellationToken cancellationToken)
    {
        File.Delete(preview);
        var start = new ProcessStartInfo(DotNet)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(project)!,
            ArgumentList = { "build", project, $"-p:MailboatPreviewFile={preview}", "-nologo", "-v:q", "-tl:off", "-clp:NoSummary" },
        };
        // The host that runs this tool points MSBuild at its own SDK, which may not be the one the project's global.json names.
        foreach (var name in start.Environment.Keys.Where(k => k.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            start.Environment.Remove(name);
        }
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        using var process = Process.Start(start)!;
        var lines = new List<string>();
        var reading = Task.WhenAll(ReadAsync(process.StandardOutput), ReadAsync(process.StandardError));
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        // Not to the end of the pipes: a build server the build started can hold them open.
        await Task.WhenAny(reading, Task.Delay(TimeSpan.FromSeconds(2), cancellationToken));

        List<string> said;
        lock (lines)
        {
            said = [.. lines];
        }
        if (process.ExitCode != 0)
        {
            var errors = said.Where(l => Error().IsMatch(l)).Select(l => FromProject().Replace(l.Trim(), "").Replace(start.WorkingDirectory + Path.DirectorySeparatorChar, "", StringComparison.Ordinal)).Distinct().ToList();
            return new(null, errors.Count > 0 ? errors : said, []);
        }
        if (!File.Exists(preview))
        {
            return new(null, [$"{Path.GetFileName(project)} built, but not as a templates project. Fix: <PackageReference Include=\"Mailboat\" /> in the project itself, one TargetFramework, and a Mailboat no older than this tool ({Cli.Version})."], []);
        }
        return new(preview, [], [.. (await File.ReadAllLinesAsync(preview, cancellationToken)).Where(l => l.StartsWith("folder|", StringComparison.Ordinal)).Select(l => l["folder|".Length..]).Where(Directory.Exists).Distinct()]);

        async Task ReadAsync(StreamReader reader)
        {
            while (await reader.ReadLineAsync(CancellationToken.None) is { } line)
            {
                lock (lines)
                {
                    lines.Add(line);
                }
            }
        }
    }

    /// <summary>The dotnet that runs this tool, for what it runs in turn.</summary>
    public static string DotNet { get; } =
        Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host && File.Exists(host) ? host
        : Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet" ? Environment.ProcessPath!
        : "dotnet";

    /// <summary>Folders no source of the project is in.</summary>
    public static bool Ignored(string folder) => folder is "bin" or "obj" or "node_modules" or "artifacts" || folder.StartsWith('.');

    private static IEnumerable<string> Projects(string folder)
    {
        foreach (var project in Directory.EnumerateFiles(folder, "*.csproj"))
        {
            yield return project;
        }
        foreach (var below in Directory.EnumerateDirectories(folder).Where(d => !Ignored(Path.GetFileName(d))))
        {
            foreach (var project in Projects(below))
            {
                yield return project;
            }
        }
    }

    [GeneratedRegex("""<PackageReference\s+Include="Mailboat"|build/Mailboat\.targets""")]
    private static partial Regex Reference();

    [GeneratedRegex(@"\berror\s+[A-Z]+\d+|: error\b|\berror :")]
    private static partial Regex Error();

    // The project, and the link after a rule's message, which names its explain already.
    [GeneratedRegex(@"( \(https://github\.com/rkingon/mailboat/[^)]*\))? \[[^\]]+proj\]$")]
    private static partial Regex FromProject();
}
