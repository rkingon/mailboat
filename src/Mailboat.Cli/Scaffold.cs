using System.Text.RegularExpressions;

namespace Mailboat.Cli;

/// <summary><c>new</c>: a templates project with one email, its stylesheet and its samples.</summary>
internal static partial class Scaffold
{
    /// <param name="path">Where it goes, from <paramref name="from"/>: its last part is the project's name.</param>
    public static void Write(string from, string path)
    {
        path = path.TrimEnd('/', Path.DirectorySeparatorChar);
        var folder = Path.GetFullPath(path, from);
        var name = Path.GetFileName(folder);
        if (!Name().IsMatch(name))
        {
            throw new CliException($"'{name}' isn't a project's name. Fix: letters, digits and dots, <YourApp>.Emails, or the path to one, src/<YourApp>.Emails.");
        }
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
        {
            throw new CliException($"{folder} isn't empty, and nothing in it was touched. Fix: another name, or an empty folder.");
        }
        var central = Central(from: Path.GetDirectoryName(folder)!);
        Directory.CreateDirectory(folder);
        foreach (var (file, text) in Files(name, central is null))
        {
            File.WriteAllText(Path.Combine(folder, file), text.ReplaceLineEndings("\n"));
        }
        Console.WriteLine($"""
            Created {path}, with one email in Welcome.razor.{(central is null ? "" : $"\nIts version goes in {central}: <PackageVersion Include=\"Mailboat\" Version=\"{Cli.Version}\" />")}

              dotnet mailboat dev --project {path}
            """);
    }

    /// <summary>The repository's central package versions, where it keeps them.</summary>
    private static string? Central(string from)
    {
        for (var at = new DirectoryInfo(from); at is not null; at = at.Parent)
        {
            var props = Path.Combine(at.FullName, "Directory.Packages.props");
            if (File.Exists(props))
            {
                return props;
            }
        }
        return null;
    }

    private static IEnumerable<(string File, string Text)> Files(string name, bool versioned)
    {
        yield return ($"{name}.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk.Razor">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Mailboat"{(versioned ? $" Version=\"{Cli.Version}\"" : "")} />
              </ItemGroup>
            </Project>

            """);
        yield return ("_Imports.razor", "@using Mailboat\n");
        yield return ("emails.css", """
            :root {
                --brand: #1d4ed8;
                --ink: #111827;
                --page: #f3f4f6;
                --paper: #ffffff;
            }

            @media (prefers-color-scheme: dark) {
                :root {
                    --ink: #f9fafb;
                    --page: #111827;
                    --paper: #1f2937;
                }
            }

            .page {
                padding: 32px 16px;
                background-color: var(--page);
                color: var(--ink);
                font-family: Helvetica, Arial, sans-serif;
            }

            .card {
                padding: 32px;
                background-color: var(--paper);
                border-radius: 8px;
            }

            .action {
                background-color: var(--brand);
                border-radius: 6px;
            }

            """);
        yield return ("Welcome.razor", """
            @inherits EmailTemplate<Welcome, WelcomeModel>

            <EmailDocument Preview="Confirm your address to get started" class="page">
                <Container>
                    <Section class="card">
                        <Heading>Welcome, @Model.Name</Heading>
                        <Paragraph>Confirm your address and you're ready to go.</Paragraph>
                        <Button Href="@Model.ConfirmUrl" class="action">Confirm your address</Button>
                    </Section>
                </Container>
            </EmailDocument>

            @code {
                public override string Subject => $"Welcome, {Model.Name}";

                public override IEnumerable<EmailSample<WelcomeModel>> Samples() =>
                [
                    new("Ada", new("Ada", "https://app.example/confirm")),
                ];
            }

            """);
        yield return ("WelcomeModel.cs", $"namespace {name};\n\npublic sealed record WelcomeModel(string Name, string ConfirmUrl);\n");
    }

    [GeneratedRegex(@"^[A-Za-z_]\w*(\.[A-Za-z_]\w*)*$")]
    private static partial Regex Name();
}
