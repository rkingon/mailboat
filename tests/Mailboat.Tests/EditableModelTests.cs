using System.Text.Json;
using System.Text.Json.Nodes;
using Mailboat.Preview;
using Mailboat.Sample;

namespace Mailboat.Tests;

public sealed class EditableModelTests
{
    public enum Berth { Inner, Outer }

    public sealed record Line(string Name, decimal Amount)
    {
        public string Loud => Name.ToUpperInvariant();
    }

    public sealed record Booking(long Id, string? Note, Berth Berth, DateOnly From, IReadOnlyList<Line> Lines, bool Paid = false)
    {
        public required Uri Site { get; init; }

        public decimal Total => Lines.Sum(l => l.Amount);
    }

    public sealed class Guarded(string name)
    {
        public string Name { get; } = name;

        public string Secret { get; private set; } = "";

        public static Guarded With(string secret) => new("Ada") { Secret = secret };
    }

    private static readonly Booking Sample = new(9007199254740993, null, Berth.Outer, new(2026, 12, 28), [new("Rope", 24.50m)]) { Site = new("https://a.example/") };

    [Fact]
    public void A_model_comes_back_as_it_was_but_for_what_was_edited()
    {
        var model = EditableModel.Of(typeof(Booking), Sample);
        Assert.Null(model.Problem);
        var values = model.Values!.AsObject();
        values["Note"] = "Late";
        values["Lines"]!.AsArray().Add(new JsonObject { ["Name"] = "Fender", ["Amount"] = "18" });

        var edited = Assert.IsType<Booking>(EditableModel.Read(typeof(Booking), values.Deserialize<JsonElement>()));

        Assert.Equal((9007199254740993, "Late", Berth.Outer, 42.50m), (edited.Id, edited.Note, edited.Berth, edited.Total));
        Assert.Equal("24.50", edited.Lines[0].Amount.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void What_a_model_works_out_is_not_a_field()
    {
        var model = EditableModel.Of(typeof(Booking), Sample);
        Assert.Null(model.Values!["Total"]);
        Assert.Null(model.Values["Lines"]![0]!["Loud"]);
        Assert.Null(model.Schema!["properties"]!["Total"]);
        Assert.Equal(["Inner", "Outer"], model.Schema["properties"]!["Berth"]!["enum"]!.AsArray().Select(v => (string)v!));
    }

    [Fact]
    public void A_model_an_edit_would_lose_something_of_says_so() =>
        Assert.Contains("Fix:", EditableModel.Of(typeof(Guarded), Guarded.With("kept")).Problem);

    public class Berthed
    {
        public string Name { get; init; } = "";
    }

    public sealed class Moored : Berthed
    {
        public string Rope { get; init; } = "";
    }

    public sealed record Holding(string Name)
    {
        [System.Text.Json.Serialization.JsonIgnore]
        public string Secret { get; init; } = "";

        [System.Text.Json.Serialization.JsonIgnore]
        public string Loud => Name.ToUpperInvariant();

        public Berthed? Boat { get; init; }

        public object? Anything { get; init; }

        public JsonElement? Payload { get; init; }

#pragma warning disable CA1051 // Fields are what's tested.
        public int Count;
#pragma warning restore CA1051
    }

    public static TheoryData<Holding> Lossy =>
    [
        new Holding("Ada") { Secret = "kept" },
        new Holding("Ada") { Boat = new Moored { Name = "Tern", Rope = "Hemp" } },
        new Holding("Ada") { Anything = 42 },
        new Holding("Ada") { Payload = JsonDocument.Parse("""{ "id": [9007199254740993] }""").RootElement },
    ];

    [Theory]
    [MemberData(nameof(Lossy), DisableDiscoveryEnumeration = true)]
    public void What_an_edit_would_change_unseen_is_not_editable(Holding model) =>
        Assert.Contains("Fix:", EditableModel.Of(typeof(Holding), model).Problem);

    [Fact]
    public void A_field_and_what_json_ignores_but_comes_back_are_editable()
    {
        var model = EditableModel.Of(typeof(Holding), new Holding("Ada") { Count = 42, Boat = new() { Name = "Tern" }, Payload = JsonDocument.Parse("""{ "id": "a" }""").RootElement });
        Assert.Null(model.Problem);
        var edited = Assert.IsType<Holding>(EditableModel.Read(typeof(Holding), model.Values.Deserialize<JsonElement>()));
        Assert.Equal((42, "Tern"), (edited.Count, edited.Boat!.Name));
    }

    [Fact]
    public void A_model_json_cannot_hold_says_so() =>
        Assert.Contains("can't be read as JSON", EditableModel.Of(typeof(Func<int>), () => 1).Problem);

    [Theory]
    [InlineData("""{ "Name": "Ada", "Berth": 1 }""", "Berth")]
    [InlineData("""{ "Name": null, "Berth": "B1" }""", "Name")]
    public void An_entry_of_the_wrong_type_names_where(string json, string where)
    {
        var refused = Assert.Throws<EmailRenderException>(() => EditableModel.Read(typeof(WelcomeModel), JsonDocument.Parse(json).RootElement));
        Assert.StartsWith(where, refused.Message, StringComparison.Ordinal);
        Assert.Contains("Fix:", refused.Message);
    }

    [Fact]
    public async Task An_edited_model_is_what_renders_and_the_samples_own_is_still_what_is_given()
    {
        var requests = string.Join('\n', new[]
        {
            new PreviewRequest(1, "Mailboat.Sample.Welcome", "No berth yet", "https://a.example/", JsonDocument.Parse("""{ "Name": "Edsger", "Berth": "C3" }""").RootElement),
            new PreviewRequest(2, "Mailboat.Sample.Welcome", "No berth yet", "https://a.example/"),
        }.Select(r => JsonSerializer.Serialize(r, PreviewProtocol.Json)));
        using var output = new StringWriter();
        await PreviewHost.RunAsync(typeof(Welcome).Assembly, new StringReader(requests), output);

        var answers = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonSerializer.Deserialize<PreviewResponse>(l, PreviewProtocol.Json)!).ToList();
        Assert.Equal("Welcome aboard, Edsger", answers[0].Email!.Subject);
        Assert.Contains("C3", answers[0].Email!.Html);
        Assert.Equal("Grace", (string)answers[0].Email!.Model!.Values!["Name"]!);
        Assert.Equal("Welcome aboard, Grace", answers[1].Email!.Subject);
    }
}
