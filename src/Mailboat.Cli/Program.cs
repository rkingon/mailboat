using System.Reflection;
using Mailboat.Cli;

return await Cli.RunAsync(args);

namespace Mailboat.Cli
{
    /// <summary>What a person did that a command can't go on from: said as it is, with no stack.</summary>
    internal sealed class CliException(string message) : Exception(message);

    internal static class Cli
    {
        private const string Help = """
            dotnet mailboat <command>

              dev      Preview every template in the browser, live as its files change
                         --project <path>   the templates project, or a folder with one below it
                         --port <port>      5310, or the next one free, unless given
              check    Render every sample, and fail on what a mail client would break
                         --project <path>
              export   Write every sample as .html and .txt
                         --project <path>   --output <folder>   --base-url <https://your-app/>
              new      Scaffold a templates project: dotnet mailboat new src/<YourApp>.Emails
              explain  Why a rule exists, and the shape it wants: dotnet mailboat explain MAIL001
              version  This tool's version
            """;

        public static string Version { get; } =
            typeof(Cli).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

        public static async Task<int> RunAsync(string[] args)
        {
            using var stop = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                stop.Cancel();
            };
            try
            {
                switch (args)
                {
                    case [WorkerSide.Command, var preview]:
                        await WorkerSide.RunAsync(preview);
                        return 0;
                    case ["dev", .. var rest]:
                        await DevServer.RunAsync(new Options(rest, "project", "port"), stop.Token);
                        return 0;
                    case ["check", .. var rest]:
                        return await Samples.CheckAsync(new Options(rest, "project"), stop.Token);
                    case ["export", .. var rest]:
                        return await Samples.ExportAsync(new Options(rest, "project", "output", "base-url"), stop.Token);
                    case ["new", var path]:
                        Scaffold.Write(Directory.GetCurrentDirectory(), path);
                        return 0;
                    case ["explain", var rule]:
                        Console.WriteLine(Rulebook.Section(rule));
                        return 0;
                    case ["version" or "--version"]:
                        Console.WriteLine(Version);
                        return 0;
                    case [] or ["help" or "--help" or "-h"]:
                        Console.WriteLine(Help);
                        return 0;
                    default:
                        Console.Error.WriteLine($"mailboat has no command '{string.Join(' ', args)}'.\n\n{Help}");
                        return 2;
                }
            }
            catch (CliException e)
            {
                await Console.Error.WriteLineAsync(e.Message);
                return 1;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return 130;
            }
        }
    }

    /// <summary>A command's <c>--name value</c> pairs.</summary>
    internal sealed class Options
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public Options(string[] args, params string[] names)
        {
            for (var i = 0; i < args.Length; i += 2)
            {
                var name = args[i].StartsWith("--", StringComparison.Ordinal) ? args[i][2..] : "";
                if (!names.Contains(name) || i + 1 >= args.Length)
                {
                    throw new CliException($"'{args[i]}' isn't an option here{(names.Contains(name) ? " without a value" : "")}. Fix: {string.Join(", ", names.Select(n => $"--{n} <{n}>"))}.");
                }
                _values[name] = args[i + 1];
            }
        }

        public string? this[string name] => _values.GetValueOrDefault(name);
    }

    /// <summary>docs/rules.md, by rule.</summary>
    internal static class Rulebook
    {
        public static string Section(string rule)
        {
            using var reader = new StreamReader(typeof(Rulebook).Assembly.GetManifestResourceStream("rules.md")!);
            var sections = reader.ReadToEnd().ReplaceLineEndings("\n").Split("\n## ").Skip(1).ToList();
            return sections.Find(s => s.StartsWith(rule + ":", StringComparison.OrdinalIgnoreCase))?.TrimEnd()
                ?? throw new CliException($"There's no rule {rule}. The rules:\n{string.Join('\n', sections.Select(s => "  " + s.Split('\n')[0]))}");
        }
    }
}
