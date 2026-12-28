using System.Reflection;
using System.Text;
using System.Text.Json;

namespace Mailboat.Preview;

/// <summary>A templates assembly's emails, found and rendered by name.</summary>
internal static class Samples
{
    /// <summary>Every template of <paramref name="assembly"/>, by full name.</summary>
    public static IReadOnlyList<Type> Templates(Assembly assembly) =>
        [.. assembly.GetTypes().Where(t => t is { IsAbstract: false, ContainsGenericParameters: false } && typeof(IEmailTemplate).IsAssignableFrom(t))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)];

    public static IReadOnlyList<(string Name, Email Email)> Of(Type template)
    {
        var made = template.GetConstructor(Type.EmptyTypes) is null
            ? throw new EmailRenderException($"{template.Name} takes constructor parameters, so its samples can't be read. Fix: put what it says in its model.")
            : (IEmailTemplate)Activator.CreateInstance(template)!;
        List<(string Name, Email Email)> samples = [.. made.SampleEmails()];
        if (samples.Count == 0)
        {
            throw new EmailRenderException($"{template.Name} has no samples, so nothing previews or tests it. Fix: public override IEnumerable<EmailSample<<YourModel>>> Samples() => [new(\"<Name>\", new(...))].");
        }
        return samples.GroupBy(s => s.Name, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } twice
            ? throw new EmailRenderException($"{template.Name} has two samples named '{twice.Key}'. Fix: name each for what it shows.")
            : samples;
    }
}

/// <summary>The app's side of <c>dotnet mailboat</c>: called by the tool's worker, by name, in the process that loaded the app's templates.</summary>
internal static class PreviewHost
{
    public static async Task RunAsync(Assembly templates, TextReader requests, TextWriter responses)
    {
        while (await requests.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            var request = JsonSerializer.Deserialize<PreviewRequest>(line, PreviewProtocol.Json)!;
            PreviewResponse response;
            try
            {
                response = request.Template is null
                    ? new(request.Id, PreviewProtocol.Version, Templates: [.. Mailboat.Preview.Samples.Templates(templates).Select(Listed)])
                    : new(request.Id, PreviewProtocol.Version, Email: await RenderAsync(templates, request).ConfigureAwait(false));
            }
#pragma warning disable CA1031 // Whatever a template throws is the preview's to show.
            catch (Exception e)
#pragma warning restore CA1031
            {
                response = new(request.Id, PreviewProtocol.Version, Error: Said(e));
            }
            await responses.WriteLineAsync(JsonSerializer.Serialize(response, PreviewProtocol.Json)).ConfigureAwait(false);
            await responses.FlushAsync().ConfigureAwait(false);
        }
    }

    private static PreviewTemplate Listed(Type template)
    {
        try
        {
            return new(template.FullName!, template.Name, [.. Mailboat.Preview.Samples.Of(template).Select(s => s.Name)]);
        }
#pragma warning disable CA1031 // One template's samples failing leaves the others listed.
        catch (Exception e)
#pragma warning restore CA1031
        {
            return new(template.FullName!, template.Name, [], Said(e));
        }
    }

    private static async Task<PreviewEmail> RenderAsync(Assembly templates, PreviewRequest request)
    {
        var template = Mailboat.Preview.Samples.Templates(templates).FirstOrDefault(t => t.FullName == request.Template)
            ?? throw new EmailRenderException($"There's no template {request.Template} in this build.");
        var sample = Mailboat.Preview.Samples.Of(template).FirstOrDefault(s => s.Name == request.Sample);
        if (sample.Email is null)
        {
            throw new EmailRenderException($"{template.Name} has no sample named '{request.Sample}' in this build.");
        }
        var renderer = new EmailRenderer(new MailboatOptions { BaseUrl = request.BaseUrl is null ? null : new Uri(request.BaseUrl) });
        var (email, findings) = await renderer.InspectAsync(sample.Email).ConfigureAwait(false);
        return new(email.Subject, email.Html, email.Text, Encoding.UTF8.GetByteCount(email.Html), findings);
    }

    private static string Said(Exception e) => e is EmailRenderException ? e.Message : e.ToString();
}
