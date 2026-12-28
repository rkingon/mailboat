using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace Mailboat.Cli.Tests;

/// <summary>Each test leaves the consumer as it found it; they run one at a time.</summary>
public sealed class ConsumerTests(Consumer consumer) : IClassFixture<Consumer>
{
    [Fact]
    public async Task A_host_sends_what_the_project_it_references_has_and_keeps_its_own_css()
    {
        var html = await Consumer.SucceedAsync(consumer.Host, "dotnet", "run", "--project", consumer.Host);

        Assert.Contains("href=\"https://harbor.example/confirm\"", html);
        Assert.Contains("background-color:#1d4ed8", html);
        Assert.Matches("<p style=\"[^\"]*color:#010101[^\"]*\">New</p>", html);
        Assert.Matches("<p style=\"[^\"]*font-weight:bold[^\"]*\">Direct</p>", html);

        var isolated = Directory.EnumerateFiles(Path.Combine(consumer.Host, "obj"), "Page.razor.rz.scp.css", SearchOption.AllDirectories).First();
        Assert.Matches(@"\.page-only\[b-\w+\]", File.ReadAllText(isolated));
    }

    [Fact]
    public async Task Check_passes_a_clean_project_and_fails_one_a_client_would_break()
    {
        var (exit, output) = await consumer.MailboatAsync("check", "--project", consumer.Emails);
        Assert.True(exit == 0, output);
        Assert.Contains("Welcome / Ada: ok", output);

        consumer.Edit("Harbor.Emails/Welcome.razor", "class=\"designed\"", "class=\"@(\"nowhere\")\"");
        (exit, output) = await consumer.MailboatAsync("check", "--project", consumer.Emails);
        consumer.Edit("Harbor.Emails/Welcome.razor", "class=\"@(\"nowhere\")\"", "class=\"designed\"");
        Assert.Equal(1, exit);
        Assert.Contains("class=\"nowhere\" is in no stylesheet", output);
    }

    [Fact]
    public async Task Export_writes_each_sample()
    {
        var output = Path.Combine(consumer.Root, "out");
        var (exit, said) = await consumer.MailboatAsync("export", "--project", consumer.Emails, "--output", output);

        Assert.True(exit == 0, said);
        Assert.Contains("Welcome, Ada", File.ReadAllText(Path.Combine(output, "Harbor.Emails.Welcome", "Ada.html")));
        Assert.Contains("Confirm your address (https://app.example/confirm)", File.ReadAllText(Path.Combine(output, "Harbor.Emails.Welcome", "Ada.txt")));
    }

    [Fact]
    public async Task Dev_shows_each_edit_without_a_restart()
    {
        using var client = new HttpClient { BaseAddress = new Uri($"http://localhost:{FreePort()}") };
        using var dev = consumer.StartMailboat("dev", "--project", consumer.Emails, "--port", client.BaseAddress.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        _ = dev.StandardOutput.ReadToEndAsync();
        _ = dev.StandardError.ReadToEndAsync();
        try
        {
            await ShowsAsync(client, "Welcome", "Ada", "background-color:#1d4ed8");
            var first = Workers(dev);

            consumer.Edit("Harbor.Emails/emails.css", "--brand: #1d4ed8", "--brand: #020202");
            await ShowsAsync(client, "Welcome", "Ada", "background-color:#020202");

            consumer.Edit("Harbor.Emails/Welcome.razor", "new(\"Ada\", new(\"Ada\",", "new(\"Grace\", new(\"Grace\",");
            await ShowsAsync(client, "Welcome", "Grace", "Welcome, Grace");

            consumer.Edit("Harbor.Design/Badge.razor", "@Label</", "@Label!</");
            await ShowsAsync(client, "Welcome", "Grace", "New!</p>");

            consumer.Write("Harbor.Emails/Goodbye.razor", """
                @inherits EmailTemplate<Goodbye, string>
                <EmailDocument><Paragraph class="gone">Bye, @Model</Paragraph></EmailDocument>
                @code {
                    public override string Subject { get { Console.WriteLine("said aloud"); return "Bye"; } }
                    public override IEnumerable<EmailSample<string>> Samples() => [new("One", "Ada")];
                }
                """);
            consumer.Write("Harbor.Emails/Goodbye.razor.css", ".gone { color: #030303; }");
            await ShowsAsync(client, "Goodbye", "One", "color:#030303");

            // A build that fails says why, and leaves the last email up.
            consumer.Edit("Harbor.Emails/Goodbye.razor.css", "color: #030303", "display: flex");
            using (var state = await StateAsync(client, s => s.GetProperty("errors").GetArrayLength() > 0))
            {
                Assert.StartsWith("Goodbye.razor.css(1,9): error MAIL002:", state.RootElement.GetProperty("errors")[0].GetString(), StringComparison.Ordinal);
            }
            await ShowsAsync(client, "Goodbye", "One", "color:#030303");
            File.Delete(Path.Combine(consumer.Emails, "Goodbye.razor"));
            File.Delete(Path.Combine(consumer.Emails, "Goodbye.razor.css"));
            using (await StateAsync(client, s => s.GetProperty("errors").GetArrayLength() == 0 && s.GetProperty("templates").GetArrayLength() == 1))
            {
            }

            // The last build's process is ended just after the next one's templates are up.
            var last = Workers(dev);
            for (var waited = Stopwatch.StartNew(); last.Count > 1 && waited.Elapsed < TimeSpan.FromSeconds(10); await Task.Delay(100))
            {
                last = Workers(dev);
            }
            Assert.Single(last);
            Assert.Empty(first.Intersect(last));

            using var elsewhere = new HttpRequestMessage(HttpMethod.Get, "/") { Headers = { Host = "elsewhere.example" } };
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(elsewhere)).StatusCode);
            using var answer = await RenderAsync(client, "Welcome", "Grace", new { Name = "Edsger", ConfirmUrl = "/confirm" });
            Assert.Equal("Welcome, Edsger", answer.RootElement.GetProperty("email").GetProperty("subject").GetString());
            using var frame = await client.GetAsync(new Uri($"/_mailboat/frame?render={answer.RootElement.GetProperty("frame").GetInt32()}&scheme=dark", UriKind.Relative));
            Assert.Contains("sandbox", Assert.Single(frame.Headers.GetValues("Content-Security-Policy")));
            var framed = await frame.Content.ReadAsStringAsync();
            Assert.Contains("Welcome, Edsger", framed);
            Assert.Contains("@media (min-width:0px)", framed);
            using var simple = new StringContent("{}", System.Text.Encoding.UTF8, "text/plain");
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await client.PostAsync(new Uri("/_mailboat/email", UriKind.Relative), simple)).StatusCode);
            foreach (var malformed in new[] { "null", "{}", "{" })
            {
                using var json = new StringContent(malformed, System.Text.Encoding.UTF8, "application/json");
                var refused = await client.PostAsync(new Uri("/_mailboat/email", UriKind.Relative), json);
                Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
                Assert.Contains("Fix:", await refused.Content.ReadAsStringAsync());
            }

            if (!OperatingSystem.IsWindows())
            {
                using var kill = Process.Start("kill", [dev.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
                await dev.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                Assert.DoesNotContain(last, Alive);
            }
        }
        finally
        {
            if (!dev.HasExited)
            {
                dev.Kill(entireProcessTree: true);
            }
            File.Delete(Path.Combine(consumer.Emails, "Goodbye.razor"));
            File.Delete(Path.Combine(consumer.Emails, "Goodbye.razor.css"));
            Undo("Harbor.Emails/emails.css", "--brand: #020202", "--brand: #1d4ed8");
            Undo("Harbor.Emails/Welcome.razor", "new(\"Grace\", new(\"Grace\",", "new(\"Ada\", new(\"Ada\",");
            Undo("Harbor.Design/Badge.razor", "@Label!</", "@Label</");
        }
    }

    private void Undo(string path, string from, string to) =>
        consumer.Write(path, File.ReadAllText(Path.Combine(consumer.Root, path)).Replace(from, to, StringComparison.Ordinal));

    private static async Task ShowsAsync(HttpClient client, string template, string sample, string expected)
    {
        var last = "";
        for (var waited = Stopwatch.StartNew(); waited.Elapsed < TimeSpan.FromSeconds(30); await Task.Delay(200))
        {
            try
            {
                using var answer = await RenderAsync(client, template, sample);
                last = answer.RootElement.TryGetProperty("email", out var email) ? email.GetProperty("html").GetString()! : answer.RootElement.GetRawText();
            }
            catch (HttpRequestException e)
            {
                last = e.Message;
            }
            if (last.Contains(expected, StringComparison.Ordinal))
            {
                return;
            }
        }
        Assert.Fail($"{template} / {sample} never showed {expected}; last:\n{last}");
    }

    private static async Task<JsonDocument> RenderAsync(HttpClient client, string template, string sample, object? model = null)
    {
        using var asked = new StringContent(JsonSerializer.Serialize(new { template = "Harbor.Emails." + template, sample, model }), System.Text.Encoding.UTF8, "application/json");
        using var answered = await client.PostAsync(new Uri("/_mailboat/email", UriKind.Relative), asked);
        return JsonDocument.Parse(await answered.Content.ReadAsStringAsync());
    }

    private static async Task<JsonDocument> StateAsync(HttpClient client, Func<JsonElement, bool> until)
    {
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var events = await client.GetStreamAsync(new Uri("/_mailboat/events", UriKind.Relative), patience.Token);
        using var reader = new StreamReader(events);
        while (await reader.ReadLineAsync(patience.Token) is { } line)
        {
            if (line.StartsWith("data: ", StringComparison.Ordinal))
            {
                var state = JsonDocument.Parse(line["data: ".Length..]);
                if (!state.RootElement.GetProperty("building").GetBoolean() && until(state.RootElement))
                {
                    return state;
                }
                state.Dispose();
            }
        }
        throw new InvalidOperationException("The events ended.");
    }

    /// <summary>The processes <paramref name="dev"/> renders in, by id; none are looked for on Windows.</summary>
    private static List<int> Workers(Process dev)
    {
        if (OperatingSystem.IsWindows())
        {
            return [0];
        }
        using var ps = Process.Start(new ProcessStartInfo("ps", ["-axo", "pid=,ppid=,args="]) { RedirectStandardOutput = true })!;
        var mine = $" {dev.Id} ";
        return [.. ps.StandardOutput.ReadToEnd().Split('\n').Where(l => l.Contains(mine, StringComparison.Ordinal) && l.Contains("__worker", StringComparison.Ordinal))
            .Select(l => int.Parse(l.Trim().Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture))];
    }

    private static bool Alive(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
