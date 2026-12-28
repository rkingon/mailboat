using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Mailboat.Preview;

/// <summary>A sample's model as JSON a person can edit, and back.</summary>
internal static class EditableModel
{
    private static readonly JsonSerializerOptions Whole = Options(new DefaultJsonTypeInfoResolver());

    /// <summary>Without what the model works out itself, which an edit couldn't set.</summary>
    private static readonly JsonSerializerOptions Settable = Options(new DefaultJsonTypeInfoResolver { Modifiers = { OnlySettable } });

    public static PreviewModel Of(Type type, object? model)
    {
        try
        {
            var values = JsonSerializer.SerializeToNode(model, type, Settable);
            // Compared whole: what JSON leaves behind would go missing from the email at the first edit.
            var back = JsonSerializer.SerializeToNode(JsonSerializer.Deserialize(values, type, Settable), type, Whole);
            return JsonNode.DeepEquals(back, JsonSerializer.SerializeToNode(model, type, Whole))
                ? new(values, Settable.GetJsonSchemaAsNode(type, new() { TreatNullObliviousAsNonNullable = true }))
                : new(Problem: $"{type.Name} doesn't come back from JSON as it was, so it can't be edited here. Fix: give every property it holds a constructor parameter or an init.");
        }
#pragma warning disable CA1031 // A model that can't be edited still previews.
        catch (Exception e)
#pragma warning restore CA1031
        {
            return new(Problem: $"{type.Name} can't be read as JSON, so it can't be edited here: {e.Message}");
        }
    }

    public static object? Read(Type type, JsonElement edited)
    {
        try
        {
            return edited.Deserialize(type, Settable);
        }
        catch (JsonException e)
        {
            var at = e.Path is null or "$" ? type.Name : e.Path.Replace("$.", "", StringComparison.Ordinal);
            throw new EmailRenderException($"{at} can't be what was entered. Fix: a value of its type, or Reset.", e);
        }
    }

    private static void OnlySettable(JsonTypeInfo type)
    {
        if (type.Kind == JsonTypeInfoKind.Object)
        {
            foreach (var property in type.Properties.Where(p => p.Set is null && p.AssociatedParameter is null).ToList())
            {
                type.Properties.Remove(property);
            }
        }
    }

    private static JsonSerializerOptions Options(IJsonTypeInfoResolver resolver) => new()
    {
        TypeInfoResolver = resolver,
        Converters = { new JsonStringEnumConverter() },
        NumberHandling = JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString,
        RespectNullableAnnotations = true,
    };
}
