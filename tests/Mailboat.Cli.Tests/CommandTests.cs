namespace Mailboat.Cli.Tests;

public sealed class CommandTests
{
    [Fact]
    public void Explain_prints_one_rules_section()
    {
        var section = Rulebook.Section("mail002");
        Assert.StartsWith("MAIL002: Layout holds in every client", section, StringComparison.Ordinal);
        Assert.DoesNotContain("MAIL003:", section);
        Assert.Contains("MAIL001: ", Assert.Throws<CliException>(() => Rulebook.Section("MAIL999")).Message);
    }

    [Theory]
    [InlineData("--prot", "1")]
    [InlineData("--port")]
    public void An_option_that_is_not_one_is_refused(params string[] args) =>
        Assert.Contains("Fix: --port <port>.", Assert.Throws<CliException>(() => new Options(args, "port")).Message);

    [Fact]
    public void New_never_writes_over_what_is_there()
    {
        var folder = Directory.CreateTempSubdirectory("mailboat-new-");
        try
        {
            Scaffold.Write(folder.FullName, "Harbor.Emails");
            Assert.Contains("isn't empty", Assert.Throws<CliException>(() => Scaffold.Write(folder.FullName, "Harbor.Emails")).Message);
            Assert.Contains("isn't a project's name", Assert.Throws<CliException>(() => Scaffold.Write(folder.FullName, "src/Harbor-Emails")).Message);
            Assert.Contains("Version=", File.ReadAllText(Path.Combine(folder.FullName, "Harbor.Emails", "Harbor.Emails.csproj")));

            File.WriteAllText(Path.Combine(folder.FullName, "Directory.Packages.props"), "<Project />");
            Scaffold.Write(folder.FullName, "Central.Emails");
            Assert.DoesNotContain("Version=", File.ReadAllText(Path.Combine(folder.FullName, "Central.Emails", "Central.Emails.csproj")));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("src/Harbor.Emails")]
    [InlineData("./src/Harbor.Emails/")]
    public void New_takes_a_path_whose_last_part_is_the_name(string path)
    {
        var folder = Directory.CreateTempSubdirectory("mailboat-path-");
        try
        {
            Scaffold.Write(folder.FullName, path);
            Assert.Contains("namespace Harbor.Emails;", File.ReadAllText(Path.Combine(folder.FullName, "src", "Harbor.Emails", "WelcomeModel.cs")));
            Assert.True(File.Exists(Path.Combine(folder.FullName, "src", "Harbor.Emails", "Harbor.Emails.csproj")));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void The_templates_project_is_found_below_a_folder()
    {
        var folder = Directory.CreateTempSubdirectory("mailboat-find-");
        try
        {
            Assert.Contains("No project", Assert.Throws<CliException>(() => ProjectBuild.Find(folder.FullName)).Message);
            Scaffold.Write(folder.FullName, "One.Emails");
            Assert.EndsWith("One.Emails.csproj", ProjectBuild.Find(folder.FullName), StringComparison.Ordinal);
            Scaffold.Write(folder.FullName, "Two.Emails");
            Assert.Contains("Several projects", Assert.Throws<CliException>(() => ProjectBuild.Find(folder.FullName)).Message);
            Assert.EndsWith("Two.Emails.csproj", ProjectBuild.Find(Path.Combine(folder.FullName, "Two.Emails")), StringComparison.Ordinal);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(true, "@media (min-width:0px) and (max-width: 600px){}@media (max-width:0px){}")]
    [InlineData(false, "@media (max-width:0px) and (max-width: 600px){}@media (min-width:0px){}")]
    public void A_scheme_is_shown_whatever_the_machines_is(bool dark, string expected) =>
        Assert.Equal(expected, DevServer.Scheme("@media (prefers-color-scheme: dark) and (max-width: 600px){}@media (prefers-color-scheme:light){}", dark));
}
