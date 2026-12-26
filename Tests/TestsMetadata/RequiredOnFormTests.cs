// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using Newtonsoft.Json;

namespace A2v10.Metadata.Tests;

/* A required field the edit form has no place for is refused at the load: the record would be
 * refused for a field the user cannot fill. And 'visible' on a field required unconditionally - a
 * hidden required field. Over the storage of TestApp's document/, the declarations written here.
 * See a2v10-md-skill, forms.md -> "Що падає гучно", rules.md -> visible.
 */
public class RequiredOnFormTests
{
    static readonly AppPlatformId PlatformId = new(typeof(Int64));

    static async Task<TableMetadata> StorageAsync() =>
        Assert.IsType<NormalEndpointMetadata>(
            await TestHost.GetService<DatabaseMetadataProvider>().GetEndpointAsync(null, "document", String.Empty)).Storage;

    static async Task Build(String json)
    {
        var storage = await StorageAsync();
        var declaration = JsonConvert.DeserializeObject<DeclarationMetadata>(json, JsonSettings.CamelCaseSerializerSettings)!;
        declaration.Bake(storage).BuildForms(storage, PlatformId);
    }

    static async Task<String> Refused(String json) =>
        (await Assert.ThrowsAsync<InvalidOperationException>(() => Build(json))).Message;

    const String StockTab = """{ "is": "tabs", "elements": [ { "is": "tab", "scope": "Rows", "kind": "Stock", "fields": [ "Item", "Qty" ] } ] }""";

    static String Form(String body) => $$"""{ "edit": { "is": "page", "body": [ {{body}} ] } }""";

    [Fact]
    public async Task A_required_field_not_on_the_form_is_refused()
    {
        var message = await Refused($$"""
            { "rules": { "required": [ "Agent", "Date" ] },
              "forms": {{Form("""{ "is": "group", "fields": [ "Date" ] }""")}} }
            """);

        Assert.Equal("form 'edit': required [Agent] - not on the form, so the record is refused for a field the user cannot fill. "
            + "Place each on the form (a row field where the form shows its row set), or drop it from 'required'.", message);
    }

    // anywhere on the form: a nested group, the taskpad
    [Fact]
    public async Task A_required_field_anywhere_on_the_form_is_placed()
    {
        await Build($$"""
            { "rules": { "required": [ "Agent", "StoreTo" ] },
              "forms": { "edit": { "is": "page",
                "taskpad": { "is": "taskpad", "elements": [ { "is": "group", "fields": [ "StoreTo" ] } ] },
                "body": [ { "is": "group", "elements": [ { "is": "group", "fields": [ "Agent" ] } ] } ] } } }
            """);
    }

    // a condition is a requirement too - and so the rules of an operation, which are 'when' under its code
    [Fact]
    public async Task A_required_field_under_when_counts()
    {
        var message = await Refused($$"""
            { "rules": { "when": [ { "test": "this.Sum > 1000", "required": [ "StoreTo" ] } ] },
              "forms": {{Form("""{ "is": "group", "fields": [ "Date" ] }""")}} }
            """);

        Assert.StartsWith("form 'edit': required [StoreTo]", message);
    }

    [Fact]
    public async Task A_required_row_field_not_on_the_tab_of_its_row_set_is_refused()
    {
        var message = await Refused($$"""
            { "details": { "Rows": { "kinds": { "Stock": { "rules": { "required": [ "Item", "Price" ] } } } } },
              "forms": {{Form(StockTab)}} }
            """);

        Assert.StartsWith("form 'edit': required [StockRows.Price]", message);
    }

    // a tab with no fields carries the whole row
    [Fact]
    public async Task A_tab_without_fields_places_every_field_of_the_row()
    {
        await Build($$"""
            { "details": { "Rows": { "kinds": { "Stock": { "rules": { "required": [ "Price" ] } } } } },
              "forms": {{Form("""{ "is": "tabs", "elements": [ { "is": "tab", "scope": "Rows", "kind": "Stock" } ] }""")}} }
            """);
    }

    // a row set the form does not show gets no row from it: a payment over the shared table has no goods
    [Fact]
    public async Task A_row_set_the_form_does_not_show_requires_nothing_of_it()
    {
        await Build($$"""
            { "details": { "Rows": { "kinds": { "Service": { "rules": { "required": [ "Item" ] } } } } },
              "forms": {{Form(StockTab)}} }
            """);
    }

    [Theory]
    [InlineData("""{ "rules": { "required": [ "Agent" ], "visible": { "Agent": "this.Sum > 0" } } }""", "visible: [Agent] are required unconditionally")]
    [InlineData("""{ "details": { "Rows": { "rules": { "required": [ "Item" ], "visible": { "Item": "this.Qty > 0" } } } } }""", "visible: [Item] of StockRows are required unconditionally")]
    public async Task Visible_on_a_field_required_unconditionally_is_refused(String json, String message)
    {
        var storage = await StorageAsync();
        var declaration = JsonConvert.DeserializeObject<DeclarationMetadata>(json, JsonSettings.CamelCaseSerializerSettings)!;

        var ex = Assert.Throws<InvalidOperationException>(() => declaration.Bake(storage));
        Assert.StartsWith(message, ex.Message);
    }

    // both may hold one test: an expression is not read
    [Fact]
    public async Task Visible_beside_a_required_under_when_passes()
    {
        var storage = await StorageAsync();
        var declaration = JsonConvert.DeserializeObject<DeclarationMetadata>("""
            { "rules": { "visible": { "DueDate": "this.Manual" }, "when": [ { "test": "this.Manual", "required": [ "DueDate" ] } ] } }
            """, JsonSettings.CamelCaseSerializerSettings)!;

        declaration.Bake(storage);
    }
}
