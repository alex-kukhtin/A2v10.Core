// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using Newtonsoft.Json;

using A2v10.Metadata;
using A2v10.Services;

namespace A2v10.Metadata.Tests;

// 'fixed' limits an endpoint over the table it shares: without 'storage' there is nothing to limit it against
public class FixedTests
{
    static DeclarationMetadata Declaration(String json) =>
        JsonConvert.DeserializeObject<DeclarationMetadata>(json, JsonSettings.CamelCaseSerializerSettings)!;

    [Theory]
    [InlineData("x", "document/x/metadata.json")]
    [InlineData("", "document/metadata.json")]
    public void Fixed_on_an_own_table_is_refused(String name, String file)
    {
        var declaration = Declaration("""{ "table": "Documents", "fixed": { "Kind": "In" } }""");

        var ex = Assert.Throws<InvalidOperationException>(() =>
            DatabaseMetadataProvider.CheckShapeSource("document", "document", name, declaration));
        Assert.Contains($"{file}: declares 'fixed' without 'storage'", ex.Message);
    }

    [Fact]
    public void Fixed_over_a_storage_passes()
    {
        var declaration = Declaration("""{ "storage": "/document", "fixed": { "Kind": "In" } }""");

        DatabaseMetadataProvider.CheckShapeSource("document", "document", "receipt", declaration);
    }
}
