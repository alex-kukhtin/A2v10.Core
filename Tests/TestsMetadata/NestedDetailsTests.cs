// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Data;
using System.Dynamic;
using System.Text.RegularExpressions;

using Newtonsoft.Json;

using A2v10.Infrastructure;
using A2v10.Metadata.Cli;
using A2v10.Services;
using A2v10.Xaml;

namespace A2v10.Metadata.Tests;

/* A collection inside a collection: what the declaration makes of it. The names, and that every check
 * of a collection reaches the second level - a walker that stops at the first drops it without a word.
 */
public class NestedDetailsTests
{
    private const String Packing = """
        {
            "table": "Packings",
            "model": "Packing",
            "fields": { "Number": { "type": "autonum" } },
            "details": {
                "Rows": {
                    "model": "Row",
                    "fields": { "Kind": { "type": "rowKind" }, "Qty": { "type": "qty" } },
                    "kinds": { "Stock": {}, "Service": {} },
                    "details": {
                        "Parts": { "model": "Part", "fields": { "Code": { "type": "string" }, "Qty": { "type": "qty" } } }
                    }
                },
                "Packages": {
                    "model": "Package",
                    "fields": { "Weight": { "type": "qty" } },
                    "details": {
                        "Parts": { "model": "PackagePart", "fields": { "Code": { "type": "string" } } }
                    }
                }
            }
        }
        """;

    private static TableMetadata Shape(String json)
    {
        var table = JsonConvert.DeserializeObject<TableMetadata>(json, JsonSettings.CamelCaseSerializerSettings)!;
        table.SetDefaults(TableKind.Document, "document", "packing");
        return table;
    }

    private static DeclarationMetadata Declaration(String json) =>
        JsonConvert.DeserializeObject<DeclarationMetadata>(json, JsonSettings.CamelCaseSerializerSettings)!;

    private static void Check(TableMetadata table)
    {
        DatabaseMetadataProvider.CheckNames(table, "document", "packing");
        DatabaseMetadataProvider.CheckPlatformColumns(table, "document", "packing");
        DatabaseMetadataProvider.CheckOnePerTable(table, "document", "packing");
        DatabaseMetadataProvider.CheckCompanyColumn(table, "document", "packing");
        DatabaseMetadataProvider.CheckImageColumns(table, "document", "packing");
        SetRows.Check(table, "document/packing/metadata.json");
    }

    // 'Rows' without kinds, and whatever stands inside the row beside its fields
    private static String WithRows(String inRow, String rowFields = "\"Qty\": { \"type\": \"qty\" }", String beside = "") => $$"""
        {
            "table": "Packings", "model": "Packing",
            "fields": { "Number": { "type": "autonum" } },
            "details": { "Rows": { "model": "Row", "fields": { {{rowFields}} }, "details": { {{inRow}} } }{{beside}} }
        }
        """;

    [Fact]
    public void Names_of_a_nested_collection()
    {
        var table = Shape(Packing);
        Check(table);

        Assert.Equal(["Rows", "Rows.Parts", "Packages", "Packages.Parts"], table.AllDetails().Select(d => d.Path));

        var parts = table.Details["Rows"].Details["Parts"];
        Assert.Equal("PackingRowsParts", parts.Table);
        Assert.Equal("doc.[Packing.Row.Part.Meta.TableType]", parts.SqlTableTypeName);
        Assert.Equal("Row", parts.MasterField);
        Assert.Equal("Row", parts.AllColumns().Single(c => c.Type == ColumnType.Master).Name);
        Assert.Equal("PackingPackagesParts", table.Details["Packages"].Details["Parts"].Table);

        // the first level keeps the names it is deployed under
        Assert.Equal("PackingRows", table.Details["Rows"].Table);
        Assert.Equal("doc.[Packing.Row.Meta.TableType]", table.Details["Rows"].SqlTableTypeName);
    }

    [Fact]
    public void Three_levels()
    {
        var table = Shape(WithRows("\"Boxes\": { \"model\": \"Box\", \"details\": { \"Codes\": { \"model\": \"Code\" } } }"));
        Check(table);

        var codes = table.AllDetails().Last();
        Assert.Equal("Rows.Boxes.Codes", codes.Path);
        Assert.Equal("PackingRowsBoxesCodes", codes.Table.Table);
        Assert.Equal("doc.[Packing.Row.Box.Code.Meta.TableType]", codes.Table.SqlTableTypeName);
        Assert.Equal("Box", codes.Table.MasterField);
        Assert.Same(table.Details["Rows"].Details["Boxes"], codes.Master);
    }

    [Fact]
    public void Kinds_split_a_collection_of_the_record_only()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Shape(WithRows(
            "\"Parts\": { \"model\": \"Part\", \"fields\": { \"Kind\": { \"type\": \"rowKind\" } }, \"kinds\": { \"New\": {} } }")));
        Assert.Contains("details 'Parts' inside 'Rows' declares kinds (New)", ex.Message);
    }

    [Theory]
    [InlineData("\"Parts\": { \"fields\": { \"Code\": { \"type\": \"string\" } } }", "details 'Rows.Parts' does not declare 'model'")]
    [InlineData("\"Parts\": { \"model\": \"Row\" }", "TRow - duplicate name")]
    [InlineData("\"Parts\": { \"model\": \"Part\", \"fields\": { \"Count\": { \"type\": \"qty\" }, \"a$b\": { \"type\": \"string\" } } }", "'a$b' (details.Rows.Parts.fields)")]
    [InlineData("\"Parts\": { \"model\": \"Part\", \"fields\": { \"ParentId\": { \"type\": \"string\" } } }", "details 'Rows.Parts', field 'ParentId'")]
    [InlineData("\"Qty\": { \"model\": \"Part\" }", "Qty - duplicate name")]
    [InlineData("\"Parts\": { \"model\": \"Part\", \"fields\": { \"Line\": { \"type\": \"rowNumber\" } } }", "details 'Rows.Parts': [Line]")]
    [InlineData("\"Parts\": { \"model\": \"Part\", \"fields\": { \"Company\": { \"type\": \"company\", \"target\": \"/catalog/company\" } } }", "[Company] in 'Rows.Parts' is 'company'")]
    [InlineData("\"Parts\": { \"model\": \"Part\", \"fields\": { \"Photo\": { \"type\": \"image\" } } }", "[Photo] in 'Rows.Parts' is 'image'")]
    [InlineData("\"Parts\": { \"model\": \"Part\", \"values\": [ { \"id\": \"A\" } ] }", "'values' inside details 'Rows.Parts'")]
    public void A_check_of_a_collection_reaches_the_second_level(String nested, String message)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Check(Shape(WithRows(nested))));
        Assert.Contains(message, ex.Message);
    }

    // the composed table name of one level spells the key of another; the server compares without case
    [Fact]
    public void Two_collections_do_not_land_in_one_table()
    {
        var table = Shape(WithRows("\"Parts\": { \"model\": \"Part\" }", beside: ", \"Rowsparts\": { \"model\": \"Other\" }"));
        var ex = Assert.Throws<InvalidOperationException>(() => Check(table));
        Assert.Contains("details 'Rows.Parts' and 'Rowsparts' land in one table", ex.Message);
    }

    [Fact]
    public void Rules_of_an_operation_reach_a_nested_collection()
    {
        var table = Shape("""
            {
                "table": "Packings", "model": "Packing",
                "fields": { "Number": { "type": "autonum" }, "Operation": { "type": "operation" } },
                "details": { "Rows": { "model": "Row", "details": { "Parts": { "model": "Part", "fields": { "Code": { "type": "string" } } } } } }
            }
            """);
        var file = Declaration("""{ "details": { "Rows": { "details": { "Parts": { "rules": { "required": [ "Code" ] } } } } } }""");
        var declaration = new DeclarationMetadata()
        {
            OperationDeclarations = [new OperationDeclaration("in", "packing.in", [], new(), file.Details)]
        };

        var parts = declaration.Bake(table).Details["Rows"].Details["Parts"].RowSets.Single();
        var when = Assert.Single(parts.Rules.When);
        Assert.Equal(["Code"], when.Required);
        Assert.Contains("=== 'packing.in'", when.Test);
    }

    [Fact]
    public void Properties_of_an_operation_are_refused_on_a_nested_collection()
    {
        var file = JsonConvert.DeserializeObject<OperationFileMetadata>("""
            {
                "post": [ { "journal": "/journal/stock" } ],
                "details": { "Rows": { "details": { "Parts": { "properties": { "Twice": { "get": "this.Qty * 2" } } } } } }
            }
            """, JsonSettings.CamelCaseSerializerSettings)!;
        var ex = Assert.Throws<InvalidOperationException>(() =>
            DatabaseMetadataProvider.ToOperationDeclaration("in.operation.json", "packing", "in", file));
        Assert.Contains("declares 'properties'", ex.Message);
    }

    [Fact]
    public void Vat_is_refused_on_a_nested_collection()
    {
        var table = Shape(WithRows("""
            "Parts": { "model": "Part", "fields": { "Sum": { "type": "amount" }, "Vat": { "type": "amount" }, "Rate": { "type": "enum", "target": "/enum/vatrate" } } }
            """));
        var vat = String.Join(", ", VatRoles.All.Where(r => r.IsRequired).Select(r => $"\"{r.Name}\": \"Sum\""));
        var declaration = Declaration($$"""{ "details": { "Rows": { "details": { "Parts": { "rules": { "vat": { {{vat}} } } } } } } }""");
        var ex = Assert.Throws<InvalidOperationException>(() => declaration.Bake(table));
        Assert.Contains("vat: declared on 'Parts' inside 'Row'", ex.Message);
    }

    [Fact]
    public void Foreign_keys_go_level_by_level_and_only_a_row_cascades()
    {
        var sql = SqlDbGenerator.CreateForeignKeysScript([Shape(Packing)]);

        Assert.Contains("alter table doc.[PackingRowsParts] add\n        constraint FK_PackingRowsParts_Row_PackingRows foreign key ([Row]) references doc.[PackingRows]([Id]) on delete cascade;", sql.ReplaceLineEndings("\n"));
        Assert.Contains("foreign key ([Package]) references doc.[PackingPackages]([Id]) on delete cascade;", sql);
        // the first level is as it was
        Assert.Contains("foreign key ([Packing]) references doc.[Packings]([Id]);", sql);
    }

    [Fact]
    public void The_master_of_a_nested_row_is_indexed()
    {
        var table = Shape(Packing);
        Assert.Contains("create index IX_PackingRowsParts_Row on doc.[PackingRowsParts] ([Row]);",
            CliDatabaseCreator.CreateIndexes(table.Details["Rows"].Details["Parts"]));
        Assert.Empty(table.Details["Rows"].Indexes);
    }

    // the edge DbRemove climbs by is the seed's, and a type nobody hashes would stay as it was deployed
    [Fact]
    public async Task The_seed_and_the_hash_see_the_second_level()
    {
        var seed = await SqlDbGenerator.GenerateMetadataSeedAsync([Shape(Packing)]);
        Assert.Contains("(N'doc', N'PackingRowsParts', null, N'doc', N'PackingRows', N'Row')", seed);
        Assert.Contains("(N'doc', N'PackingRows', null, N'doc', N'Packings', N'Packing')", seed);

        var types = SqlDbGenerator.TableTypesFingerprint([Shape(Packing)]);
        Assert.Contains("create type doc.[Packing.Row.Part.Meta.TableType] as table", types);
        Assert.Contains("create type doc.[Packing.Package.PackagePart.Meta.TableType] as table", types);
    }

    private static TableReferrer Referrer(String table, String column, Int32 level, String? master, String? masterColumn) => new()
    {
        Schema = "doc", Table = table, Column = column, Level = level,
        MasterSchema = master == null ? null : "doc", MasterTable = master, MasterColumn = masterColumn
    };

    [Fact]
    public void Void_is_asked_of_the_record_at_the_end_of_the_chain()
    {
        var sql = SqlBuilder.UsedCheck([
            Referrer("PackingRowsParts", "Item", 0, "PackingRows", "Row"),
            Referrer("PackingRowsParts", "Unit", 0, "PackingRows", "Row"),
            Referrer("PackingRowsParts", "Item", 1, "Packings", "Packing"),
            Referrer("PackingRowsParts", "Unit", 1, "Packings", "Packing"),
            Referrer("PackingRows", "Item", 0, "Packings", "Packing"),
            Referrer("Contracts", "Item", 0, null, null)
        ]).ReplaceLineEndings("\n");

        Assert.Contains("""
            exists (select 1 from doc.[PackingRowsParts] r
                    inner join doc.[PackingRows] m0 on m0.[Id] = r.[Row]
                    inner join doc.[Packings] m1 on m1.[Id] = m0.[Packing]
                    where m1.[Void] = 0 and @Id in (r.[Item], r.[Unit]))
            """.ReplaceLineEndings("\n"), sql);
        Assert.Contains("inner join doc.[Packings] m0 on m0.[Id] = r.[Packing]\n        where m0.[Void] = 0 and @Id in (r.[Item])", sql);
        Assert.Contains("exists (select 1 from doc.[Contracts] r\n        where r.[Void] = 0 and @Id in (r.[Item]))", sql);
    }

    // TestApp document/packing: 'Parts' under rows with kinds and under rows without
    private static async Task<SqlBuilder> BuilderAsync()
    {
        var provider = TestHost.GetService<DatabaseMetadataProvider>();
        var descriptor = new BuilderDescriptor()
        {
            Endpoint = await provider.GetNormalEndpointAsync(null, "document", "packing"),
            PlatformUrl = new PlatformUrl("_page/document/packing/edit/1"),
            PlatformId = await provider.GetPlatformIdAsync(null),
            UseGrants = false,
        };
        return new SqlBuilder(descriptor, TestHost.Services);
    }

    private static async Task<String> LoadSqlAsync() =>
        (await BuilderAsync()).BuildLoadPlainSqlText().ReplaceLineEndings("\n");

    [Fact]
    public async Task A_nested_collection_loads_into_the_rows_of_each_kind()
    {
        var sql = await LoadSqlAsync();

        Assert.Contains("[Parts!TPart!Array] = null,\n  [!TPacking.StockRows!ParentId] = d.[Packing]\nfrom doc.[PackingRows] d where d.[Packing] = @Id and d.[Kind] = N'Stock'\norder by d.RowNo;", sql);
        foreach (var kind in new[] { "Stock", "Service" })
            Assert.Contains($"  [!T{kind}Row.Parts!ParentId] = d1.[Row]\nfrom doc.[PackingRowsParts] d1 where d1.[Row] in "
                + $"(select d.Id from doc.[PackingRows] d where d.[Packing] = @Id and d.[Kind] = N'{kind}')\norder by d1.RowNo;", sql);
        Assert.Contains("  [!TPackage.Parts!ParentId] = d1.[Package]\nfrom doc.[PackingPackagesParts] d1 where d1.[Package] in (select d.Id from doc.[PackingPackages] d where d.[Packing] = @Id)\n", sql);

        // the reader puts a row into an object it has already read
        Assert.True(sql.IndexOf("[!TStockRow!Array]") < sql.IndexOf("[!TStockRow.Parts!ParentId]"));
    }

    // a reference of a nested row resolves by the rows it lies in, and a set it picks from comes with the card
    [Fact]
    public async Task References_of_a_nested_row_reach_the_map()
    {
        var sql = await LoadSqlAsync();

        Assert.Contains("from doc.[PackingRowsParts]\nwhere [Row] in (select [Id] from doc.[PackingRows] where [Packing] = @Id);", sql);
        Assert.Contains("select [!TRUnit!Map] = null", sql);
        Assert.Contains("select [VatRates!TVatRate!Array] = null", sql);
    }

    // a new row has no Id: the merge of the rows hands over the ones they got, by the GUID each was sent with
    [Fact]
    public async Task The_rows_are_merged_before_what_is_inside_them()
    {
        var sql = (await BuilderAsync()).MergeDetailsSql().ReplaceLineEndings("\n");

        Assert.Contains("declare @$Map$Rows table([Id] platformid null, [GUID] uniqueidentifier null);", sql);
        Assert.Contains("then delete\noutput inserted.[Id], s.[GUID] into @$Map$Rows([Id], [GUID]);", sql);
        Assert.Contains("using (select [$Master] = m.[Id], r.* from @Rows$Parts r inner join @$Map$Rows m on m.[GUID] = r.[ParentGUID]) as s\n"
            + "on t.[Id] = s.[Id] and t.[Row] = s.[$Master]\n", sql);
        Assert.Contains("when not matched by source and t.[Row] in (select [Id] from @$Map$Rows) then delete;", sql);
        Assert.Contains("from @Packages$Parts r inner join @$Map$Packages m", sql);

        Int32 At(String table) => sql.IndexOf($"merge doc.[{table}] as t");
        Assert.True(At("PackingRows") >= 0 && At("PackingRows") < At("PackingRowsParts"));
        Assert.True(At("PackingPackages") >= 0 && At("PackingPackages") < At("PackingPackagesParts"));
    }

    // the table type is positional, and the builder of the rows spells its columns on its own
    [Fact]
    public async Task What_is_sent_ties_the_rows_of_every_kind()
    {
        var item = JsonConvert.DeserializeObject<ExpandoObject>("""
            {
                "StockRows": [ { "Qty": 1, "Parts": [ { "Qty": 10, "ParentGUID": "from the client" }, { "Qty": 11 } ] }, { "Qty": 2 } ],
                "ServiceRows": [ { "Qty": 3, "Parts": [ { "Qty": 30 } ] } ]
            }
            """)!;
        var builder = await BuilderAsync();
        var sent = builder.SentDetails(item).ToDictionary(s => s.Name);

        Assert.Equal(["@StockRows", "@ServiceRows", "@Rows$Parts", "@Packages", "@Packages$Parts"], builder.SentDetails(item).Select(s => s.Name));
        Assert.Empty(sent["@Packages$Parts"].Table.Rows);

        var stock = sent["@StockRows"].Table;
        var parts = sent["@Rows$Parts"].Table;
        Assert.Equal([stock.Rows[0]["GUID"], stock.Rows[0]["GUID"], sent["@ServiceRows"].Table.Rows[0]["GUID"]],
            parts.Rows.Cast<DataRow>().Select(r => r["ParentGUID"]));

        var table = (await TestHost.GetService<DatabaseMetadataProvider>().GetNormalEndpointAsync(null, "document", "packing")).Storage;
        foreach (var node in table.AllDetails())
        {
            var type = CliDatabaseCreator.CreateTableType(node.Table);
            var data = sent.Values.First(s => s.TypeName == node.Table.SqlTableTypeName).Table;
            var order = data.Columns.Cast<DataColumn>().Select(c => type.IndexOf($"[{c.ColumnName}] ")).ToList();
            Assert.DoesNotContain(-1, order);
            Assert.Equal(order.Order(), order);
        }
        // a collection with nothing inside keeps the type it has
        var order1 = (await TestHost.GetService<DatabaseMetadataProvider>().GetNormalEndpointAsync(null, "document", "order")).Storage;
        Assert.DoesNotContain("GUID", CliDatabaseCreator.CreateTableType(order1.Details["Rows"]));
    }

    [Fact]
    public void The_middle_level_is_tied_both_ways()
    {
        var table = Shape(WithRows("\"Boxes\": { \"model\": \"Box\", \"details\": { \"Codes\": { \"model\": \"Code\" } } }"));
        Assert.Equal(["GUID", "GUID,ParentGUID", "ParentGUID"], table.AllDetails().Select(d => String.Join(',', d.Table.LinkColumns)));
        Assert.Empty(table.LinkColumns);
    }

    private static readonly AppPlatformId PlatformId = new(typeof(Int64));

    // the edit form as the author wrote it: one tab over the rows of 'Stock', with 'inner' inside each
    private static FormMetadata EditForm(String inner, String rules = "")
    {
        const String parts = "\"Parts\": { \"model\": \"Part\"";
        var json = Packing.Replace(parts, $"{parts}{rules}")[..^1] + $$"""
            , "forms": { "edit": { "is": "page", "body": [ { "is": "tabs", "elements": [
                { "is": "tab", "scope": "Rows", "kind": "Stock", "fields": [ "Qty" ], "elements": [ {{inner}} ] } ] } ] } } }
            """;
        var table = Shape(Packing);
        return Declaration(json).Bake(table).BuildForms(table, PlatformId)[Constants.FormNames.Edit];
    }

    [Fact]
    public void Rows_are_read_from_the_row_set_they_stand_in()
    {
        var tab = EditForm("""{ "is": "rows", "scope": "Parts", "fields": [ "Code", "Qty" ] }""").TabStrips().Single().Elements.Single();
        var rows = tab.Elements.Single();
        Assert.Equal(("Rows", "StockRows"), (tab.DetailsPath, tab.RowSet));
        Assert.Equal(("Rows.Parts", "Parts"), (rows.DetailsPath, rows.RowSet));
        Assert.Equal(["Code", "Qty"], rows.Members.Select(m => m.Name));
    }

    [Theory]
    [InlineData("""{ "is": "rows", "fields": [ "Code" ] }""", "'rows' with no scope")]
    [InlineData("""{ "is": "rows", "scope": "Lots", "fields": [ "Code" ] }""", "Details 'Lots' not found")]
    [InlineData("""{ "is": "rows", "scope": "Rows.Parts", "fields": [ "Code" ] }""", "Details 'Rows.Parts' not found")]
    [InlineData("""{ "is": "rows", "scope": "Parts", "kind": "Stock", "fields": [ "Code" ] }""", "declares no kinds")]
    [InlineData("""{ "is": "rows", "scope": "Parts", "name": "Parts", "fields": [ "Code" ] }""", "only a tab of the record is named")]
    [InlineData("""{ "is": "rows", "scope": "Parts", "fields": [ "Weight" ] }""", "field 'Weight' not found")]
    [InlineData("""{ "is": "group", "fields": [ "Qty" ] }""", "'group' inside the row set 'Rows'")]
    [InlineData("""{ "is": "tab", "scope": "Parts", "fields": [ "Code" ] }""", "'tab' inside the row set 'Rows'")]
    public void What_stands_inside_a_row_set_wrongly_is_refused(String inner, String message)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => EditForm(inner));
        Assert.StartsWith("form 'edit': ", ex.Message);
        Assert.Contains(message, ex.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("group")]
    [InlineData("page")]
    public void Rows_outside_a_row_set_are_refused(String? holder)
    {
        var rows = new FormElement() { Is = FormElementKind.Rows, Scope = "Parts" };
        var (parent, el) = holder switch
        {
            "group" => ((FormElementKind?)null, new FormElement() { Is = FormElementKind.Group, Elements = [rows] }),
            "page" => (FormElementKind.Tabs, new FormElement() { Is = FormElementKind.Tab, Name = "Main", Elements = [rows] }),
            _ => (null, rows)
        };
        var ex = Assert.Throws<InvalidOperationException>(() => FormElement.CheckElement(parent, el));
        Assert.StartsWith("'rows' with scope 'Parts' outside a row set", ex.Message);
    }

    [Fact]
    public void A_required_field_of_a_nested_row_has_its_place_on_rows()
    {
        const String rules = ", \"rules\": { \"required\": [ \"Code\" ] }";
        EditForm("""{ "is": "rows", "scope": "Parts", "fields": [ "Code" ] }""", rules);
        // not shown at all: no row comes from here, and there is nothing to require
        EditForm("", rules);

        var ex = Assert.Throws<InvalidOperationException>(() => EditForm("""{ "is": "rows", "scope": "Parts", "fields": [ "Qty" ] }""", rules));
        Assert.Contains("required [StockRows.Parts.Code]", ex.Message);
    }

    private static async Task<NormalEndpointMetadata> EndpointAsync() =>
        await TestHost.GetService<DatabaseMetadataProvider>().GetNormalEndpointAsync(null, "document", "packing");

    [Fact]
    public async Task The_default_form_puts_what_is_inside_a_row_under_it()
    {
        var tabs = (await EndpointAsync()).Form(Constants.FormNames.Edit).TabStrips().Single().Elements;
        Assert.Equal(["StockRows", "ServiceRows", "Packages"], tabs.Select(t => t.RowSet));
        Assert.All(tabs, t => Assert.Equal((FormElementKind.Rows, "Parts"), (t.Elements.Single().Is, t.Elements.Single().RowSet)));
        // a reference's channels as well: the row is where its target is chosen
        Assert.Equal(["RowNo", "Item", "Item.Article", "Item.Barcode", "Unit", "VatRate", "Contract", "Qty"], tabs[0].Elements[0].Fields);
        Assert.Equal(["RowNo", "Code", "Qty"], tabs[2].Elements[0].Fields);
    }

    /* The HTML the engine writes. A row's template inside a row's template, both naming their variable
     * 'row': the source of the inner loop has to be the outer one's, and everything under it the inner's.
     */
    [Fact]
    public async Task An_inner_table_is_bound_in_the_row_it_stands_under()
    {
        var endpoint = await EndpointAsync();
        var page = new XamlBuilder(endpoint, endpoint.PlatformUrl("edit")).CreateXamlContainer("edit");
        page.InitComplete();
        using var writer = new StringWriter();
        page.RenderElement(new RenderContext(page, new RenderInfo() { RootId = "el", Framework = ClientFramework.Vue2 },
            TestHost.GetService<ILocalizer>(), writer));
        var html = writer.ToString();

        String[] outer = ["Packing.StockRows", "Packing.ServiceRows", "Packing.Packages"];
        foreach (var rows in outer)
            Assert.Contains($"""<template v-for="(row, rowIndex) in {rows}"><tr :key="'r0:' + rowIndex">""", html);
        Assert.Equal(outer.Length, html.Split("""<tr v-for="(row, rowIndex) in row.Parts">""").Length - 1);

        // the line under a row of 'Stock' spans every column of it: RowNo, Item with its two channels, Agent, Qty, the cross
        var line = html[html.IndexOf("""<tr :key="'r1:' + rowIndex">""")..html.IndexOf("Packing.ServiceRows.$append")];
        Assert.StartsWith("""<tr :key="'r1:' + rowIndex"><td class="ctrl" :ColSpan="7">""", line);
        Assert.Contains("row.Parts.$append()", line);
        Assert.Contains("""@click.stop.prevent="$remove(row,""", line);
        Assert.Contains(""":item="row" prop="Qty" """.TrimEnd(), line);
        // the candidates of a set stay at the root, however deep the row
        Assert.Contains(""":items-source="$data.VatRates" """.TrimEnd(), line);
        Assert.DoesNotContain("Parent.", line);
    }

    private static async Task<ScriptBuilder> ScriptAsync(Boolean isTs)
    {
        var endpoint = await EndpointAsync();
        return new ScriptBuilder(new BuilderDescriptor()
        {
            Endpoint = endpoint,
            PlatformUrl = endpoint.PlatformUrl("edit"),
            PlatformId = PlatformId,
            UseGrants = false
        }, isTs);
    }

    // on the path - for each kind the collection stands under; on the type - once, the type is one
    [Fact]
    public async Task The_rules_of_a_nested_row_are_written_for_every_place_it_stands_at()
    {
        var js = await (await ScriptAsync(isTs: false)).CreateEditTemplate();
        foreach (var rows in new[] { "StockRows", "ServiceRows" })
        {
            Assert.Contains($"'Packing.{rows}[].Parts[].Item': `@[Error.Required]`", js);
            Assert.Contains($$"""'Packing.{{rows}}[].Parts[].Unit': {valid: 'notBlank', msg: `@[Error.Required]`, when() { return this.$Double > 10; """.TrimEnd(), js);
            Assert.Contains($$"""'Packing.{{rows}}[].Parts[].Item.change'(row) { row.Unit = row.Item.Unit; }""", js);
            Assert.Contains($"async 'Packing.{rows}[].Parts[].Item.Barcode.change'(", js);
        }
        Assert.DoesNotContain("'Packing.Packages[].Parts[].Item", js);

        Assert.Single(Regex.Matches(js, @"'TPart\.\$Double'\(\) \{ return this\.Qty \* 2; \}"));
        Assert.Single(Regex.Matches(js, @"'TPartArray\.\$Total'\(\) \{ return this\.\$sum\("));
    }

    // what tsc cannot say: a member missing from the map is an error only where a rule names it
    [Fact]
    public async Task The_map_puts_the_array_on_the_row_that_holds_it()
    {
        var map = await (await ScriptAsync(isTs: true)).CreateEditMapTS();

        String Members(String type)
        {
            var from = map.IndexOf($"export interface {type} ");
            Assert.True(from >= 0, type);
            return map[from..map.IndexOf('}', from)];
        }
        Assert.Contains("readonly Parts: TPartArray;", Members("TStockRow"));
        Assert.Contains("readonly Parts: TPartArray;", Members("TServiceRow"));
        Assert.Contains("readonly Parts: TPackagePartArray;", Members("TPackage"));
        Assert.DoesNotContain("Parts", Members("TPacking"));
        Assert.Contains("readonly $Double: any;", Members("TPart"));
        Assert.Contains("readonly $Total: any;", Members("TPartArray"));
    }

    /* A contract of a nested row: its agent is in the row that holds it, its company in the header. The
     * header has an agent of its own - the nearest is taken.
     */
    [Fact]
    public async Task An_owner_is_found_in_the_row_that_holds_the_nested_one()
    {
        var table = (await EndpointAsync()).Storage;
        var parts = table.AllDetails().First(d => d.Path == "Rows.Parts").Table;
        var contract = parts.AllColumns().Single(c => c.Name == "Contract");

        var links = contract.OwnerLinks(table.ScopesAt("Rows.Parts"), new Dictionary<String, OwnerDescriptor>());
        Assert.Equal([("Agent", 1), ("Company", 2)], links.Select(l => (l.Owner.Name, l.Level)).Order());

        var js = await (await ScriptAsync(isTs: false)).CreateEditTemplate();
        Assert.Contains("'TPart.$ContractOwners'() { return { Agent: this.$parent.$parent.Agent.$id, Company: this.$root.Packing.Company.$id }; }", js);

        var map = await (await ScriptAsync(isTs: true)).CreateEditMapTS();
        Assert.Contains("readonly $parent: TStockRow | TServiceRow;", map);
        Assert.Contains("readonly $parent: TPartArray;", map);
    }

    // the rows of a kind are a parameter each, and the holder of a part may be in either
    [Fact]
    public async Task The_save_holds_a_nested_row_against_the_row_it_was_sent_in()
    {
        var endpoint = await EndpointAsync();
        var block = SqlBuilder.OwnerCheck(endpoint.Storage, endpoint.Declaration).ReplaceLineEndings("\n")
            .Split("if exists", StringSplitOptions.RemoveEmptyEntries).Single(b => b.Contains("from @Rows$Parts s"));

        Assert.Contains("from @Rows$Parts s inner join (select * from @StockRows union all select * from @ServiceRows) p1 on p1.[GUID] = s.[ParentGUID] cross join @Packing h", block);
        Assert.Contains("p1.[Agent] is not null and not (r.[Agent] = p1.[Agent] or r.[Agent] is null)", block);
        Assert.Contains("h.[Company] is not null", block);
        Assert.DoesNotContain("h.[Agent]", block);
    }

    // the field is a reference of the row that holds it, and the name is found on the way out
    [Fact]
    public void The_rule_owner_of_a_nested_row_names_a_field_of_its_holder()
    {
        const String json = """
            { "table": "P", "model": "Packing", "fields": { "Number": { "type": "autonum" }, "Payer": { "type": "ref", "target": "/catalog/agent" } },
              "details": { "Rows": { "model": "Row", "fields": { "Agent": { "type": "ref", "target": "/catalog/agent" } },
                "details": { "Parts": { "model": "Part", "fields": { "Contract": { "type": "ref", "target": "/catalog/contract" } },
                  "rules": { "owner": { "Contract": "%" } } } } } } }
            """;
        OwnerDescriptor Owner(String holder)
        {
            var text = json.Replace("%", holder);
            return Declaration(text).Bake(Shape(text)).DetailsAt("Rows.Parts").RowSets.Single().Owners["Contract"];
        }
        Assert.Equal(("Agent", false), (Owner("Agent").Field.Name, Owner("Agent").Header));
        Assert.Equal(("Payer", true), (Owner("Payer").Field.Name, Owner("Payer").Header));
        var ex = Assert.Throws<InvalidOperationException>(() => Owner("Debtor"));
        Assert.Contains("field 'Debtor' not found in doc.[PackingRowsParts] nor in doc.[PackingRows] nor in doc.[P]", ex.Message);
    }

    // told under every kind of the row that holds it: that is where the model puts its rows
    [Fact]
    public async Task The_model_is_told_what_a_row_holds()
    {
        var endpoint = await TestHost.GetService<DatabaseMetadataProvider>().GetNormalEndpointAsync(null, "document", "packing");
        var entity = new McpEntity("packing", endpoint.Path, "document", "packing", "document", null, null);

        var info = McpProjection.Describe(endpoint, entity, _ => null);

        Assert.Equal(["StockRows", "ServiceRows", "Packages"], info.Collections.Select(c => c.Name));
        Assert.All(info.Collections, c => Assert.Equal("Parts", Assert.Single(c.Collections!).Name));
        var parts = info.Collections[0].Collections![0];
        Assert.Null(parts.Collections);
        Assert.True(parts.Fields.Single(f => f.Name == "Item").Required);
        Assert.Equal("from Item.Unit", parts.Fields.Single(f => f.Name == "Unit").Default);
        // the reference to the row it is inside of is the platform's
        Assert.DoesNotContain(parts.Fields, f => f.Name == "Row");
        Assert.Contains(info.Collections[2].Collections![0].Fields, f => f.Name == "Code");
    }

    // both sides hold the same thing inside the row, and the copy would leave it behind without a word
    [Fact]
    public void A_birth_that_would_lose_the_rows_inside_a_row_is_refused()
    {
        var entry = JsonConvert.DeserializeObject<BasedOnMetadata>("""{ "target": "/document/packing", "each": { "details": "Packages" } }""",
            JsonSettings.CamelCaseSerializerSettings)!;
        var flat = Shape("""{ "table": "T", "model": "T", "fields": { "Number": { "type": "autonum" } }, "details": { "Packages": { "model": "Package", "fields": { "Weight": { "type": "qty" } } } } }""");

        var ex = Assert.Throws<InvalidOperationException>(() => BasedOnMapping.Rows("basedOn", entry, Shape(Packing), Shape(Packing)));
        Assert.Contains("the rows of 'Packages' hold 'Parts' in both", ex.Message);

        // one side alone has nothing to lose, or nowhere to put it
        Assert.NotNull(BasedOnMapping.Rows("basedOn", entry, Shape(Packing), flat));
        Assert.NotNull(BasedOnMapping.Rows("basedOn", entry, flat, Shape(Packing)));
    }
}
