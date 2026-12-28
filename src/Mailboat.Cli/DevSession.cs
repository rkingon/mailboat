using System.Threading.Channels;
using Mailboat.Preview;

namespace Mailboat.Cli;

/// <summary>What the page shows of the build. <paramref name="Revision"/> moves with anything that could change an email.</summary>
internal sealed record DevState(int Revision, bool Building, IReadOnlyList<string> Errors, IReadOnlyList<PreviewTemplate> Templates);

/// <summary>
/// The templates as they're edited: a build a change, and the last one that worked kept on show while the next is made or
/// fixed.
/// </summary>
internal sealed class DevSession(string project) : IDisposable
{
    private static readonly HashSet<string> Sources = new(StringComparer.OrdinalIgnoreCase) { ".razor", ".css", ".cs", ".csproj", ".props", ".targets", ".resx", ".json" };
    private static readonly TimeSpan Settled = TimeSpan.FromMilliseconds(150);

    private readonly DirectoryInfo _temporary = Directory.CreateTempSubdirectory("mailboat-");
    private readonly Channel<bool> _changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private readonly string _assets = Path.Combine(Path.GetDirectoryName(project)!, "wwwroot") + Path.DirectorySeparatorChar;
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private DevState _state = new(0, true, [], []);
    private Worker? _worker;

    public DevState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    public Worker? Worker => _worker;

    /// <summary>The state, once it's no longer the one <paramref name="seen"/>.</summary>
    public async Task<DevState> NextAsync(DevState? seen, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task changed;
            lock (_gate)
            {
                if (!ReferenceEquals(_state, seen))
                {
                    return _state;
                }
                changed = _changed.Task;
            }
            await changed.WaitAsync(cancellationToken);
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        Watch([Path.GetDirectoryName(project)!]);
        _changes.Writer.TryWrite(true);
        for (var number = 0; await _changes.Reader.WaitToReadAsync(cancellationToken); number++)
        {
            // An editor's save is several events, and a branch switched is many files.
            await Task.Delay(Settled, cancellationToken);
            _changes.Reader.TryRead(out _);
            Set(s => s with { Building = true });
            await BuildAsync(number, cancellationToken);
        }
    }

    private async Task BuildAsync(int number, CancellationToken cancellationToken)
    {
        try
        {
            // A file a build: the last build's worker may still be starting from its own.
            var build = await ProjectBuild.RunAsync(project, Path.Combine(_temporary.FullName, $"{number}.txt"), cancellationToken);
            if (build.Preview is null)
            {
                Failed(build.Errors);
                return;
            }
            Watch([Path.GetDirectoryName(project)!, .. build.Folders]);
            var next = await Worker.StartAsync(build.Preview, cancellationToken);
            var last = Interlocked.Exchange(ref _worker, next);
            Set(s => new(s.Revision + 1, false, [], next.Templates));
            last?.Dispose();
            Console.WriteLine($"Built: {next.Templates.Count} {(next.Templates.Count == 1 ? "template" : "templates")}");
        }
        catch (CliException e)
        {
            Failed([e.Message]);
        }
    }

    private void Failed(IReadOnlyList<string> errors)
    {
        Set(s => s with { Building = false, Errors = errors });
        Console.WriteLine($"Not built:\n  {string.Join("\n  ", errors)}");
    }

    private void Set(Func<DevState, DevState> change)
    {
        lock (_gate)
        {
            _state = change(_state);
            var changed = _changed;
            _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            changed.SetResult();
        }
    }

    private void Watch(IEnumerable<string> folders)
    {
        foreach (var folder in folders.Where(f => !_watchers.ContainsKey(f)).Distinct().ToList())
        {
            var watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = true, InternalBufferSize = 64 * 1024 };
            watcher.Changed += (_, e) => Changed(folder, e.FullPath);
            watcher.Created += (_, e) => Changed(folder, e.FullPath);
            watcher.Deleted += (_, e) => Changed(folder, e.FullPath);
            watcher.Renamed += (_, e) =>
            {
                Changed(folder, e.OldFullPath);
                Changed(folder, e.FullPath);
            };
            // Too much at once to say what: build.
            watcher.Error += (_, _) => _changes.Writer.TryWrite(true);
            watcher.EnableRaisingEvents = true;
            _watchers[folder] = watcher;
        }
    }

    private void Changed(string folder, string path)
    {
        if (path.StartsWith(_assets, StringComparison.Ordinal))
        {
            Set(s => s with { Revision = s.Revision + 1 });
        }
        else if (Sources.Contains(Path.GetExtension(path)) && !Path.GetRelativePath(folder, path).Split(Path.DirectorySeparatorChar).SkipLast(1).Any(ProjectBuild.Ignored))
        {
            _changes.Writer.TryWrite(true);
        }
    }

    public void Dispose()
    {
        foreach (var watcher in _watchers.Values)
        {
            watcher.Dispose();
        }
        _worker?.Dispose();
        _temporary.Delete(recursive: true);
    }
}
