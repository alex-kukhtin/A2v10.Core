// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using Newtonsoft.Json;

using A2v10.Metadata;
using A2v10.Services;

namespace A2v10.Metadata.Tests;

// a trait on a kind it does nothing for is refused at load, not left silent or failing in SQL
public class TraitKindTests
{
    static TableMetadata Table(TableKind kind, String folder, String trait)
    {
        var table = JsonConvert.DeserializeObject<TableMetadata>(
            $$"""{ "traits": [ "{{trait}}" ], "fields": { "Number": { "type": "autonum" } } }""", JsonSettings.CamelCaseSerializerSettings)!;
        table.SetDefaults(kind, folder, "x");
        return table;
    }

    [Theory]
    [InlineData(TableKind.Document, "document", "hierarchy", "'hierarchy' is a trait of a catalog")]
    [InlineData(TableKind.Document, "document", "folders", "'folders' is a trait of a catalog")]
    [InlineData(TableKind.Journal, "journal", "tags", "'tags' is a trait of a catalog or a document")]
    [InlineData(TableKind.Journal, "journal", "attachments", "'attachments' is a trait of a catalog or a document")]
    public void A_trait_on_a_kind_it_does_nothing_for_is_refused(TableKind kind, String folder, String trait, String expected)
    {
        var table = Table(kind, folder, trait);

        var ex = Assert.Throws<InvalidOperationException>(() => DatabaseMetadataProvider.CheckTraits(table, folder, "x"));
        Assert.Contains(expected, ex.Message);
    }

    // a document keeps its tags in 'cat' like a catalog does (TableMetadataDefaults.CreateTagEntriesTable)
    [Theory]
    [InlineData("tags")]
    [InlineData("attachments")]
    [InlineData("audit")]
    public void A_document_takes_the_traits_of_a_record(String trait) =>
        DatabaseMetadataProvider.CheckTraits(Table(TableKind.Document, "document", trait), "document", "x");
}
