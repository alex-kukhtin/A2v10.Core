// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using Newtonsoft.Json;

using A2v10.Metadata;
using A2v10.Services;

namespace A2v10.Metadata.Tests;

// a column the platform finds by its type is one per table: with two, the first in 'fields' silently won
public class OnePerTableTests
{
    static TableMetadata Document(String json)
    {
        var table = JsonConvert.DeserializeObject<TableMetadata>(json, JsonSettings.CamelCaseSerializerSettings)!;
        table.SetDefaults(TableKind.Document, "document", "x");
        return table;
    }

    // the supplier's number typed as autonum: written first, it would take the issued number
    [Fact]
    public void Two_autonum_columns_are_refused()
    {
        var table = Document("""{ "fields": { "InNumber": { "type": "autonum" }, "Number": { "type": "autonum" } } }""");

        var ex = Assert.Throws<InvalidOperationException>(() => DatabaseMetadataProvider.CheckOnePerTable(table, "document", "x"));
        Assert.Contains("[InNumber], [Number] are all 'Autonum'", ex.Message);
    }

    [Fact]
    public void Two_row_kind_columns_in_a_collection_are_refused()
    {
        var table = Document("""
            { "fields": { "Number": { "type": "autonum" } }, "details": { "Rows": { "model": "Row", "fields": {
                "Kind": { "type": "rowKind" }, "Sort": { "type": "rowKind" } } } } }
            """);

        var ex = Assert.Throws<InvalidOperationException>(() => DatabaseMetadataProvider.CheckOnePerTable(table, "document", "x"));
        Assert.Contains("details 'Rows': [Kind], [Sort] are all 'RowKind'", ex.Message);
    }
}
