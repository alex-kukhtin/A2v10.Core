// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using Newtonsoft.Json;

namespace A2v10.Metadata.Tests;

// enum, state, autonum, profile: the loader read 'forms', 'rules', 'grants' there and dropped them
public class FormlessTests
{
    static TableMetadata Table(TableKind kind, String folder)
    {
        var table = JsonConvert.DeserializeObject<TableMetadata>("{}", JsonSettings.CamelCaseSerializerSettings)!;
        table.SetDefaults(kind, folder, "x");
        return table;
    }

    static DeclarationMetadata Declaration(String json) =>
        JsonConvert.DeserializeObject<DeclarationMetadata>(json, JsonSettings.CamelCaseSerializerSettings)!;

    [Theory]
    [InlineData(TableKind.Enum, "enum")]
    [InlineData(TableKind.State, "state")]
    [InlineData(TableKind.Autonum, "autonum")]
    public void Forms_rules_grants_on_a_kind_without_forms_are_refused(TableKind kind, String folder)
    {
        var declaration = Declaration("""
            { "forms": { "edit": { "is": "dialog" } }, "rules": { "when": [ { "test": "true", "required": [ "Name" ] } ] }, "grants": {} }
            """);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            DatabaseMetadataProvider.CheckFormless("f.json", declaration, Table(kind, folder)));
        Assert.Equal($"f.json: declares 'forms', 'rules', 'grants', and a {folder} has no forms, rules or grants - nothing reads them", ex.Message);
    }

    [Fact]
    public void A_catalog_declares_them()
    {
        DatabaseMetadataProvider.CheckFormless("f.json",
            Declaration("""{ "rules": { "required": [ "Name" ] }, "grants": {} }"""), Table(TableKind.Catalog, "catalog"));
    }
}
