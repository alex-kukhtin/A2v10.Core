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

    // without the column the collection loaded, and the first read of its rows failed in SQL
    [Fact]
    public void Kinds_without_a_row_kind_column_are_refused()
    {
        var table = Document("""
            { "fields": { "Number": { "type": "autonum" } }, "details": { "Rows": { "model": "Row",
                "fields": { "Qty": { "type": "qty" } }, "kinds": { "Stock": {}, "Service": {} } } } }
            """);

        var ex = Assert.Throws<InvalidOperationException>(() => DatabaseMetadataProvider.CheckRowKindColumn(table, "document", "x"));
        Assert.Contains("details 'Rows' declares kinds (Stock, Service) and no field of type 'rowKind'", ex.Message);
    }

    static TableMetadata Journal(String fields)
    {
        var table = JsonConvert.DeserializeObject<TableMetadata>($$"""{ "fields": {{{fields}}} }""", JsonSettings.CamelCaseSerializerSettings)!;
        table.SetDefaults(TableKind.Journal, "journal", "stock");
        return table;
    }

    [Fact]
    public void Two_direction_columns_are_refused()
    {
        var table = Journal("""
            "Document": { "type": "document", "target": "/document" }, "InOut": { "type": "direction" }, "Sign": { "type": "direction" }
            """);

        var ex = Assert.Throws<InvalidOperationException>(() => DatabaseMetadataProvider.CheckOnePerTable(table, "journal", "stock"));
        Assert.Contains("[InOut], [Sign] are all 'Direction'", ex.Message);
    }

    // the unpost deletes by it, so a journal says it at its own load, not at the first document posting there
    [Theory]
    [InlineData(TableKind.Journal, "journal")]
    [InlineData(TableKind.Ledger, "ledger")]
    public void A_journal_without_its_document_is_refused(TableKind kind, String folder)
    {
        var table = JsonConvert.DeserializeObject<TableMetadata>("""{ "fields": { "Qty": { "type": "qty" } } }""", JsonSettings.CamelCaseSerializerSettings)!;
        table.SetDefaults(kind, folder, "stock");

        var ex = Assert.Throws<InvalidOperationException>(() => DatabaseMetadataProvider.CheckProvenance(table, folder, "stock"));
        Assert.Contains("has no field of type 'document'", ex.Message);
    }

    [Theory]
    [InlineData(TableKind.Journal, "journal")]
    [InlineData(TableKind.Catalog, "catalog")]
    public void Only_a_document_posts(TableKind kind, String folder)
    {
        var table = JsonConvert.DeserializeObject<TableMetadata>("""{ "fields": { "Qty": { "type": "qty" } } }""", JsonSettings.CamelCaseSerializerSettings)!;
        table.SetDefaults(kind, folder, "x");

        var ex = Assert.Throws<InvalidOperationException>(() => DatabaseMetadataProvider.CheckPoster(table, $"{folder}/x/metadata.json"));
        Assert.Contains($"{folder}/x/metadata.json: declares 'post', and a {folder} does not post", ex.Message);
    }
}
