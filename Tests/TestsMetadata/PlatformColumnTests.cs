// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using Newtonsoft.Json;

using A2v10.Metadata;
using A2v10.Services;

namespace A2v10.Metadata.Tests;

/* A column the platform declares itself is in the record already; an author column of its type
 * would be a second one, never shown or saved, or one of two the platform picks between.
 */
public class PlatformColumnTests
{
    [Theory]
    [InlineData("""{ "fields": { "Number": { "type": "autonum" }, "Deleted": { "type": "void" } } }""", "[Deleted] is 'Void'")]
    [InlineData("""{ "fields": { "Number": { "type": "autonum" }, "Builtin": { "type": "isSystem" } } }""", "[Builtin] is 'IsSystem'")]
    [InlineData("""{ "fields": { "Number": { "type": "autonum" }, "Posted": { "type": "done" } } }""", "[Posted] is 'Done'")]
    [InlineData("""{ "fields": { "Number": { "type": "autonum" } }, "details": { "Rows": { "model": "Row", "fields": { "No": { "type": "rowNumber" } } } } }""", "details 'Rows': [No] is 'RowNumber'")]
    public void An_author_column_of_a_platform_type_is_refused(String json, String expected)
    {
        var table = JsonConvert.DeserializeObject<TableMetadata>(json, JsonSettings.CamelCaseSerializerSettings)!;
        table.SetDefaults(TableKind.Document, "document", "x");

        var ex = Assert.Throws<InvalidOperationException>(() => DatabaseMetadataProvider.CheckPlatformColumns(table, "document", "x"));
        Assert.Contains(expected, ex.Message);
        Assert.Contains("a column the platform declares itself", ex.Message);
    }
}
