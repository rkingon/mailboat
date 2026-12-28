using System.Diagnostics;
using System.Text;

namespace Mailboat.Cli.Tests;

/// <summary>
/// An app as it meets Mailboat: the packages this source packs, on a feed of their own, the tool installed from them, a
/// templates project it scaffolds, another it references, and a web host that references the first.
/// </summary>
public sealed class Consumer : IAsyncLifetime
{
    // One no other run packs, so what's restored is this source.
    private static readonly string Version = $"0.0.0-test.{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";

    // macOS's temporary folder is a link, and the SDK's static web assets fail on a project reference read through one.
    private readonly DirectoryInfo _root = new((OperatingSystem.IsMacOS() ? "/private" : "") + Directory.CreateTempSubdirectory("mailboat-consumer-").FullName);

    public string Root => _root.FullName;

    public string Emails => Path.Combine(Root, "Harbor.Emails");

    public string Design => Path.Combine(Root, "Harbor.Design");

    public string Host => Path.Combine(Root, "Harbor.Host");

    private string Tool => Path.Combine(Root, "tool", OperatingSystem.IsWindows() ? "dotnet-mailboat.exe" : "dotnet-mailboat");

    public async ValueTask InitializeAsync()
    {
        var repository = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(repository.FullName, "Mailboat.slnx")))
        {
            repository = repository.Parent!;
        }
        var feed = Path.Combine(Root, "feed");
        // Built apart, so a pack never rewrites what another test project is running from.
        var built = Path.Combine(Root, "built");
        foreach (var project in new[] { "Mailboat", "Mailboat.Cli" })
        {
            await SucceedAsync(repository.FullName, "dotnet", "pack", $"src/{project}", "-c", "Release", $"-p:Version={Version}", "--artifacts-path", built, "-o", feed);
        }
        // Its own package folder, over the machine's, which so never holds a test's version.
        var machines = Environment.GetEnvironmentVariable("NUGET_PACKAGES") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        Write("nuget.config", $"""
            <configuration>
              <config><add key="globalPackagesFolder" value="{Path.Combine(Root, "packages")}" /></config>
              <fallbackPackageFolders><clear /><add key="machine" value="{machines}" /></fallbackPackageFolders>
              <packageSources><clear /><add key="feed" value="{feed}" /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources>
            </configuration>
            """);
        await SucceedAsync(Root, "dotnet", "tool", "install", "Mailboat.Cli", "--version", Version, "--tool-path", Path.Combine(Root, "tool"));
        await SucceedAsync(Root, Tool, "new", "Harbor.Emails");
        await SucceedAsync(Root, Tool, "new", "Harbor.Design");
        foreach (var file in new[] { "Welcome.razor", "WelcomeModel.cs", "emails.css" })
        {
            File.Delete(Path.Combine(Design, file));
        }
        Write("Harbor.Design/Badge.razor", """
            <Paragraph class="badge">@Label</Paragraph>
            @code { [Parameter] public string Label { get; set; } = ""; }
            """);
        Write("Harbor.Design/Badge.razor.css", ".badge { color: #010101; }");
        Write("Harbor.Design/design.css", ".designed { font-weight: bold; }");

        Edit("Harbor.Emails/Harbor.Emails.csproj", "  <ItemGroup>", "  <ItemGroup>\n    <ProjectReference Include=\"../Harbor.Design/Harbor.Design.csproj\" />");
        Edit("Harbor.Emails/_Imports.razor", "@using Mailboat", "@using Mailboat\n@using Harbor.Design");
        Edit("Harbor.Emails/Welcome.razor", "<Button", "<Badge Label=\"New\" />\n            @if (Model.Name.Length > 0)\n            {\n                <Paragraph class=\"designed\">Direct</Paragraph>\n            }\n            <Button");

        Write("Harbor.Host/Harbor.Host.csproj", """
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
              <ItemGroup><ProjectReference Include="../Harbor.Emails/Harbor.Emails.csproj" /></ItemGroup>
            </Project>
            """);
        Write("Harbor.Host/Program.cs", """
            using Harbor.Emails;
            using Mailboat;

            var services = new ServiceCollection().AddMailboat(o => o.BaseUrl = new Uri("https://harbor.example/")).BuildServiceProvider();
            Console.Write((await services.GetRequiredService<IEmailRenderer>().RenderAsync(Welcome.For(new WelcomeModel("Ada", "/confirm")))).Html);
            """);
        Write("Harbor.Host/Page.razor", "<p class=\"page-only\" style=\"display: flex\">A page</p>");
        Write("Harbor.Host/Page.razor.css", ".page-only { display: flex; }");
    }

    public void Write(string path, string text)
    {
        var file = Path.Combine(Root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    public void Edit(string path, string from, string to)
    {
        var text = File.ReadAllText(Path.Combine(Root, path));
        Assert.Contains(from, text);
        Write(path, text.Replace(from, to, StringComparison.Ordinal));
    }

    public Task<(int Exit, string Output)> MailboatAsync(params string[] arguments) => RunAsync(Root, Tool, arguments);

    public Process StartMailboat(params string[] arguments) => Process.Start(Start(Root, Tool, arguments))!;

    public static async Task<string> SucceedAsync(string folder, string command, params string[] arguments)
    {
        var (exit, output) = await RunAsync(folder, command, arguments);
        Assert.True(exit == 0, $"{command} {string.Join(' ', arguments)} exited {exit}:\n{output}");
        return output;
    }

    private static async Task<(int Exit, string Output)> RunAsync(string folder, string command, string[] arguments)
    {
        using var process = Process.Start(Start(folder, command, arguments))!;
        var output = new StringBuilder();
        var reading = Task.WhenAll(ReadAsync(process.StandardOutput), ReadAsync(process.StandardError));
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(3));
        // A build server it started may hold the pipes open after it.
        await Task.WhenAny(reading, Task.Delay(TimeSpan.FromSeconds(2)));
        lock (output)
        {
            return (process.ExitCode, output.ToString());
        }

        async Task ReadAsync(StreamReader reader)
        {
            while (await reader.ReadLineAsync() is { } line)
            {
                lock (output)
                {
                    output.Append(line).Append('\n');
                }
            }
        }
    }

    private static ProcessStartInfo Start(string folder, string command, string[] arguments)
    {
        var start = new ProcessStartInfo(command, arguments) { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };
        // The tests' own host's, which would point the build at it.
        foreach (var name in start.Environment.Keys.Where(k => k.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            start.Environment.Remove(name);
        }
        return start;
    }

    public ValueTask DisposeAsync()
    {
        _root.Delete(recursive: true);
        return ValueTask.CompletedTask;
    }
}
