using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mailboat.Preview;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace Mailboat.Cli;

/// <summary><c>dev</c>: the page, the emails it frames, and the project's own wwwroot at the root, where a template's relative images are.</summary>
internal static partial class DevServer
{
    private const int FirstPort = 5310;

    public static async Task RunAsync(Options options, CancellationToken cancellationToken)
    {
        var project = ProjectBuild.Find(options["project"]);
        var port = options["port"] is not { } given ? FreePort()
            : int.TryParse(given, out var number) && number is > 0 and < 65536 ? number
            : throw new CliException($"--port is '{given}'. Fix: a number from 1 to 65535.");
        using var session = new DevSession(project);
        await using var app = Build(session, project, port);
        try
        {
            await app.StartAsync(cancellationToken);
        }
        catch (IOException)
        {
            throw new CliException($"Port {port} is in use. Fix: --port <another>, or none to take the next one free.");
        }
        Console.WriteLine($"Mailboat {Cli.Version}: {Path.GetFileName(project)} at http://localhost:{port}");
        // The server's own host takes Ctrl+C and a kill, and says so here.
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, app.Lifetime.ApplicationStopping);
        try
        {
            await session.RunAsync(stopping.Token);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
        }
        // An open page's event stream would hold a graceful stop.
        using var now = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        await app.StopAsync(now.Token);
    }

    private static WebApplication Build(DevSession session, string project, int port)
    {
        var builder = WebApplication.CreateEmptyBuilder(new());
        builder.WebHost.UseKestrel(o => o.Listen(IPAddress.Loopback, port, l => l.Protocols = HttpProtocols.Http1));
        builder.Services.AddRoutingCore();
        builder.Logging.ClearProviders();
        var app = builder.Build();

        var hosts = new[] { $"localhost:{port}", $"127.0.0.1:{port}" };
        app.Use(async (context, next) =>
        {
            // Another site's name pointed at this machine reads nothing.
            if (!hosts.Contains(context.Request.Host.Value, StringComparer.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            await next(context);
        });
        app.UseRouting();

        app.MapGet("/", context => AssetAsync(context, "index.html", "text/html; charset=utf-8"));
        app.MapGet("/_mailboat/app.js", context => AssetAsync(context, "app.js", "text/javascript; charset=utf-8"));
        app.MapGet("/_mailboat/model.js", context => AssetAsync(context, "model.js", "text/javascript; charset=utf-8"));
        app.MapGet("/_mailboat/app.css", context => AssetAsync(context, "app.css", "text/css; charset=utf-8"));
        app.MapGet("/_mailboat/icon.svg", context => AssetAsync(context, "icon.svg", "image/svg+xml"));
        app.MapGet("/_mailboat/events", async context =>
        {
            context.Response.ContentType = "text/event-stream";
            DevState? seen = null;
            try
            {
                while (true)
                {
                    seen = await session.NextAsync(seen, context.RequestAborted);
                    await context.Response.WriteAsync($"data: {JsonSerializer.Serialize(seen, PreviewProtocol.Json)}\n\n", context.RequestAborted);
                    await context.Response.Body.FlushAsync(context.RequestAborted);
                }
            }
            catch (OperationCanceledException)
            {
            }
        });
        var rendered = new RenderedFrames();
        app.MapPost("/_mailboat/email", async context =>
        {
            // JSON alone, which another site's page can't send here without being asked first.
            if (!context.Request.HasJsonContentType())
            {
                context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                return;
            }
            context.Response.ContentType = "application/json; charset=utf-8";
            try
            {
                var asked = await AskedAsync(context.Request);
                var email = await RenderAsync(asked.Template, asked.Sample, asked.Model, context.RequestAborted);
                await context.Response.WriteAsync(JsonSerializer.Serialize(new { email, frame = rendered.Add(email.Html) }, PreviewProtocol.Json));
            }
            catch (CliException e)
            {
                context.Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
                await context.Response.WriteAsync(JsonSerializer.Serialize(new { error = e.Message }, PreviewProtocol.Json));
            }
        });
        app.MapGet("/_mailboat/frame", async (HttpContext context, int render, string? scheme) =>
        {
            context.Response.ContentType = "text/html; charset=utf-8";
            // Sandboxed by the response, so it holds in a tab of its own too: an email runs no script, and neither does its preview.
            // Its origin is kept, with nothing in it to use that, for the page to keep the reader's place across edits.
            context.Response.Headers.ContentSecurityPolicy = "sandbox allow-same-origin allow-popups allow-popups-to-escape-sandbox; script-src 'none'; frame-src 'none'";
            if (rendered.Find(render) is not { } html)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            await context.Response.WriteAsync(Scheme(html, scheme == "dark"));
        });

        var assets = Path.Combine(Path.GetDirectoryName(project)!, "wwwroot");
        app.UseEndpoints(_ => { });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = Directory.Exists(assets) ? new PhysicalFileProvider(assets) : new NullFileProvider() });
        return app;

        static async Task<EmailRequest> AskedAsync(HttpRequest request)
        {
            try
            {
                if (await request.ReadFromJsonAsync<EmailRequest>(PreviewProtocol.Json, request.HttpContext.RequestAborted) is { Template: not null, Sample: not null } asked)
                {
                    return asked;
                }
            }
            catch (JsonException)
            {
            }
            throw new CliException("That isn't an email to render. Fix: { \"template\": \"<full name>\", \"sample\": \"<name>\" }.");
        }

        async Task<PreviewEmail> RenderAsync(string template, string sample, JsonElement? model, CancellationToken cancellationToken)
        {
            var worker = session.Worker ?? throw new CliException("Nothing is built yet.");
            return await worker.RenderAsync(template, sample, $"http://localhost:{port}/", cancellationToken, model);
        }
    }

    /// <summary>The email as a client in that scheme shows it, whatever this machine's own is.</summary>
    internal static string Scheme(string html, bool dark) =>
        PrefersScheme().Replace(html, m => m.Groups[1].Value.Equals("dark", StringComparison.OrdinalIgnoreCase) == dark ? "(min-width:0px)" : "(max-width:0px)");

    private static async Task AssetAsync(HttpContext context, string name, string type)
    {
        context.Response.ContentType = type;
        context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; frame-ancestors 'none'";
        await using var asset = typeof(DevServer).Assembly.GetManifestResourceStream("ui/" + name)!;
        await asset.CopyToAsync(context.Response.Body, context.RequestAborted);
    }

    private static int FreePort()
    {
        for (var port = FirstPort; port < FirstPort + 100; port++)
        {
            try
            {
                using var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                return port;
            }
            catch (SocketException)
            {
                // Taken: another project's dev, most often.
            }
        }
        throw new CliException($"No port from {FirstPort} to {FirstPort + 99} is free. Fix: --port <port>.");
    }

    private sealed record EmailRequest(string Template, string Sample, JsonElement? Model = null);

    /// <summary>The last emails rendered, for the frame to load as they were: an edited model is too long for its URL.</summary>
    private sealed class RenderedFrames
    {
        private const int Kept = 32;

        private readonly Lock _gate = new();
        private readonly Dictionary<int, string> _html = [];
        private int _last;

        public int Add(string html)
        {
            lock (_gate)
            {
                _html[++_last] = html;
                _html.Remove(_last - Kept);
                return _last;
            }
        }

        public string? Find(int id)
        {
            lock (_gate)
            {
                return _html.GetValueOrDefault(id);
            }
        }
    }

    [GeneratedRegex(@"\(\s*prefers-color-scheme\s*:\s*(dark|light)\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex PrefersScheme();
}
