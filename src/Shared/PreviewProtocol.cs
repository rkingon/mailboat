using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Mailboat.Preview;

/// <summary>
/// What the tool asks the app's own Mailboat, a JSON line each way over the worker's standard input and output. Compiled into
/// both, whose releases may differ, so <see cref="PreviewProtocol.Version"/> moves with any change an earlier side can't read.
/// </summary>
internal static class PreviewProtocol
{
    public const int Version = 1;

    public const string EntryType = "Mailboat.Preview.PreviewHost";

    public const string EntryMethod = "RunAsync";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
}

/// <param name="Id">Repeated in the answer.</param>
/// <param name="Template">The template to render, by its full name; null lists them all.</param>
/// <param name="Model">What to render in place of the sample's own model, as <see cref="PreviewModel.Values"/> gave it.</param>
internal sealed record PreviewRequest(int Id, string? Template = null, string? Sample = null, string? BaseUrl = null, JsonElement? Model = null);

internal sealed record PreviewResponse(int Id, int Version, IReadOnlyList<PreviewTemplate>? Templates = null, PreviewEmail? Email = null, string? Error = null);

/// <param name="Problem">Why its samples couldn't be read; null where they were.</param>
internal sealed record PreviewTemplate(string FullName, string Name, IReadOnlyList<string> Samples, string? Problem = null);

/// <param name="Model">The sample's own model, to edit; null from a Mailboat that had none to give.</param>
internal sealed record PreviewEmail(string Subject, string Html, string Text, int Bytes, IReadOnlyList<string> Findings, PreviewModel? Model = null);

/// <param name="Values">The model as JSON, its numbers as strings: a browser's would round a long or a decimal.</param>
/// <param name="Schema">Its JSON Schema, which a form is made from.</param>
/// <param name="Problem">Why it can't be edited; null where it can.</param>
internal sealed record PreviewModel(JsonNode? Values = null, JsonNode? Schema = null, string? Problem = null);
