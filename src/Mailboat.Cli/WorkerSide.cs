using System.Reflection;
using System.Runtime.Loader;
using Mailboat.Preview;

namespace Mailboat.Cli;

/// <summary>
/// The process that holds one build's templates: it loads them, and hands its standard input and output to their own
/// Mailboat. A process rather than an unloadable context, so nothing a template leaves running or static outlives its build.
/// </summary>
internal static class WorkerSide
{
    public const string Command = "__worker";

    public static async Task RunAsync(string preview)
    {
        var lines = await File.ReadAllLinesAsync(preview);
        var target = lines.First(l => l.StartsWith("target|", StringComparison.Ordinal))["target|".Length..];
        var references = lines.Where(l => l.StartsWith("reference|", StringComparison.Ordinal)).Select(l => l["reference|".Length..])
            .GroupBy(p => Path.GetFileNameWithoutExtension(p), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        AssemblyLoadContext.Default.Resolving += (_, name) =>
        {
            var file = name.CultureName is { Length: > 0 } culture
                ? Path.Combine(Path.GetDirectoryName(target)!, culture, name.Name + ".dll")
                : references.GetValueOrDefault(name.Name!);
            return file is not null && File.Exists(file) ? Load(file) : null;
        };

        // What a template writes to the console would break the protocol's lines.
        using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        using var input = new StreamReader(Console.OpenStandardInput());
        Console.SetOut(Console.Error);

        var templates = Load(target);
        var run = Assembly.Load(new AssemblyName("Mailboat")).GetType(PreviewProtocol.EntryType)
            ?.GetMethod(PreviewProtocol.EntryMethod, BindingFlags.Public | BindingFlags.Static, [typeof(Assembly), typeof(TextReader), typeof(TextWriter)])
            ?? throw new InvalidOperationException($"The project's Mailboat has no {PreviewProtocol.EntryType}. Fix: reference Mailboat {Cli.Version}, this tool's version.");
        await (Task)run.Invoke(null, [templates, input, output])!;
    }

    // From its bytes: a file loaded by path is locked on Windows, and the next build writes it.
    private static Assembly Load(string file)
    {
        using var assembly = new MemoryStream(File.ReadAllBytes(file));
        var symbols = Path.ChangeExtension(file, ".pdb");
        using var pdb = File.Exists(symbols) ? new MemoryStream(File.ReadAllBytes(symbols)) : null;
        return AssemblyLoadContext.Default.LoadFromStream(assembly, pdb);
    }
}
