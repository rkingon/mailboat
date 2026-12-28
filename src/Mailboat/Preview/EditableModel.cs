using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Mailboat.Preview;

/// <summary>A sample's model as JSON a person can edit, and back.</summary>
internal static class EditableModel
{
    /// <summary>With everything a template can read of the model, whether or not JSON would carry it.</summary>
    private static readonly JsonSerializerOptions Whole = Options(new DefaultJsonTypeInfoResolver { Modifiers = { Everything } }, new Untyped());

    /// <summary>Without what the model works out itself, which an edit couldn't set.</summary>
    private static readonly JsonSerializerOptions Settable = Options(new DefaultJsonTypeInfoResolver { Modifiers = { OnlySettable } });

    public static PreviewModel Of(Type type, object? model)
    {
        try
        {
            var values = JsonSerializer.SerializeToNode(model, type, Settable);
            if (HasNumber(values))
            {
                return new(Problem: $"{type.Name} holds JSON with a number in it, which a browser could round, so it can't be edited here. Fix: a property of the number's own type, as long or decimal.");
            }
            // Compared whole: what JSON leaves behind would go missing from the email at the first edit.
            var back = JsonSerializer.SerializeToNode(JsonSerializer.Deserialize(values, type, Settable), type, Whole);
            return JsonNode.DeepEquals(back, JsonSerializer.SerializeToNode(model, type, Whole))
                ? new(values, Settable.GetJsonSchemaAsNode(type, new() { TreatNullObliviousAsNonNullable = true }))
                : new(Problem: $"{type.Name} doesn't come back from JSON as it was, so it can't be edited here. Fix: give everything it holds a type of its own and a constructor parameter or an init, with no [JsonIgnore].");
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

    private static void Everything(JsonTypeInfo type)
    {
        if (type.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }
        // A subclass comes back as the type it was declared as.
        Add(" type", typeof(string), o => o.GetType().FullName);
        var carried = type.Properties.Where(p => p.Get is not null).Select(p => (p.AttributeProvider as MemberInfo)?.Name).ToHashSet();
        foreach (var property in type.Type.GetProperties().Where(p => p.GetMethod is { IsPublic: true, IsStatic: false } && p.GetIndexParameters().Length == 0 && !carried.Contains(p.Name)))
        {
            Add($" {property.DeclaringType}.{property.Name}", property.PropertyType, property.GetValue);
        }
        foreach (var field in type.Type.GetFields().Where(f => !f.IsStatic && !carried.Contains(f.Name)))
        {
            Add($" {field.DeclaringType}.{field.Name}", field.FieldType, field.GetValue);
        }

        void Add(string name, Type of, Func<object, object?> get)
        {
            var added = type.CreateJsonPropertyInfo(of, name);
            added.Get = get;
            type.Properties.Add(added);
        }
    }

    /// <summary>Every number of a type of its own is a string by now.</summary>
    private static bool HasNumber(JsonNode? node) => node switch
    {
        JsonObject o => o.Any(p => HasNumber(p.Value)),
        JsonArray a => a.Any(HasNumber),
        _ => node?.GetValueKind() == JsonValueKind.Number,
    };

    /// <summary>What's declared an <see cref="object"/>, with the type it is: it would come back as JSON instead.</summary>
    private sealed class Untyped : JsonConverter<object>
    {
        public override bool CanConvert(Type typeToConvert) => typeToConvert == typeof(object);

        public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            writer.WriteStringValue(value.GetType().FullName);
            if (value.GetType() != typeof(object))
            {
                JsonSerializer.Serialize(writer, value, value.GetType(), options);
            }
            writer.WriteEndArray();
        }
    }

    private static JsonSerializerOptions Options(IJsonTypeInfoResolver resolver, params JsonConverter[] converters)
    {
        var options = new JsonSerializerOptions
        {
            TypeInfoResolver = resolver,
            IncludeFields = true,
            Converters = { new JsonStringEnumConverter() },
            NumberHandling = JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString,
            RespectNullableAnnotations = true,
        };
        foreach (var converter in converters)
        {
            options.Converters.Add(converter);
        }
        return options;
    }
}
