using System.Diagnostics;
using System.Text.Json;
using Mailboat.Preview;

namespace Mailboat.Cli;

/// <summary>This side of a <see cref="WorkerSide"/>: one request at a time, and the process ended with it.</summary>
internal sealed class Worker : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly Process _process;
    private readonly SemaphoreSlim _one = new(1);
    private int _id;

    private Worker(Process process) => _process = process;

    public int ProcessId => _process.Id;

    /// <summary>The build's templates, each with its samples.</summary>
    public IReadOnlyList<PreviewTemplate> Templates { get; private set; } = [];

    public static async Task<Worker> StartAsync(string preview, CancellationToken cancellationToken)
    {
        var worker = new Worker(Process.Start(new ProcessStartInfo(ProjectBuild.DotNet)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            ArgumentList = { typeof(Worker).Assembly.Location, WorkerSide.Command, preview },
        })!);
        try
        {
            worker.Templates = (await worker.AskAsync(new(0), cancellationToken)).Templates ?? [];
            return worker;
        }
        catch
        {
            worker.Dispose();
            throw;
        }
    }

    public async Task<PreviewEmail> RenderAsync(string template, string sample, string baseUrl, CancellationToken cancellationToken, JsonElement? model = null) =>
        (await AskAsync(new(0, template, sample, baseUrl, model), cancellationToken)).Email!;

    private async Task<PreviewResponse> AskAsync(PreviewRequest request, CancellationToken cancellationToken)
    {
        await _one.WaitAsync(cancellationToken);
        try
        {
            var id = ++_id;
            await _process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request with { Id = id }, PreviewProtocol.Json));
            await _process.StandardInput.FlushAsync(CancellationToken.None);
            // Read to its answer even if the asker left: the next request's answer comes after it.
            while (true)
            {
                var line = await _process.StandardOutput.ReadLineAsync(CancellationToken.None).AsTask().WaitAsync(Patience, CancellationToken.None)
                    ?? throw new CliException("The process that renders the templates ended. What it said is above.");
                var response = JsonSerializer.Deserialize<PreviewResponse>(line, PreviewProtocol.Json)!;
                if (response.Version != PreviewProtocol.Version)
                {
                    throw new CliException($"This tool ({Cli.Version}) and the project's Mailboat don't speak the same preview protocol. Fix: the same version of both.");
                }
                if (response.Id == id)
                {
                    return response.Error is null ? response : throw new CliException(response.Error);
                }
            }
        }
        catch (TimeoutException)
        {
            _process.Kill(entireProcessTree: true);
            throw new CliException($"A template took more than {Patience.TotalSeconds:0} seconds to render, so its process was ended. Fix: a template renders the model it's given, and waits for nothing.");
        }
        catch (Exception e) when (e is IOException or InvalidOperationException)
        {
            throw new CliException("The process that renders the templates ended. Its next build starts another.");
        }
        finally
        {
            _one.Release();
        }
    }

    public void Dispose()
    {
        try
        {
            _process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // It ended first.
        }
        _process.Dispose();
    }
}
