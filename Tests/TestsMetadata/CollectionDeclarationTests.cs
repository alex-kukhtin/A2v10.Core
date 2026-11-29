// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using Newtonsoft.Json;

namespace A2v10.Metadata.Tests;

/* 'details' holds the same record type as the root, so a key only the root answers deserializes on a
 * collection too - and vanishes unless the bake refuses it (DeclarationBake.BakeCollection).
 */
public class CollectionDeclarationTests
{
    [Theory]
    [InlineData("""{ "details": { "Rows": { "initialValues": { "Qty": { "source": "literal", "value": 1 } } } } }""", "initialValues: declared on 'Rows'")]
    [InlineData("""{ "details": { "Rows": { "forms": { "edit": { "is": "dialog" } } } } }""", "forms: declared on 'Rows'")]
    public async Task A_key_of_the_root_is_refused_on_a_collection(String json, String message)
    {
        var endpoint = await TestHost.GetService<DatabaseMetadataProvider>().GetEndpointAsync(null, "document", String.Empty);
        var storage = Assert.IsType<NormalEndpointMetadata>(endpoint).Storage;
        var declaration = JsonConvert.DeserializeObject<DeclarationMetadata>(json, JsonSettings.CamelCaseSerializerSettings)!;

        var ex = Assert.Throws<InvalidOperationException>(() => declaration.Bake(storage));
        Assert.StartsWith(message, ex.Message);
    }

    // a second level reaches neither the deploy nor the load, so it is refused rather than lost
    [Fact]
    public void A_collection_inside_a_collection_is_refused()
    {
        var table = JsonConvert.DeserializeObject<TableMetadata>("""
            { "fields": { "Number": { "type": "autonum" } }, "details": { "Rows": { "details": { "Lots": {} } } } }
            """, JsonSettings.CamelCaseSerializerSettings)!;

        var ex = Assert.Throws<InvalidOperationException>(() => table.SetDefaults(TableKind.Document, "document", "waybill"));
        Assert.Contains("details 'Rows' declares 'details' of its own (Lots)", ex.Message);
    }
}
