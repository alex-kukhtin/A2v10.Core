// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Dynamic;

using Newtonsoft.Json;

using A2v10.Metadata;
using A2v10.Services;

namespace A2v10.Metadata.Tests;

/* Belonging: a reference to an owned record picks among those whose owner is the matching field
 * beside it. TestApp: catalog/contract belongs to an agent (Owner) and a company (Company); the
 * document holds a contract in the header and in its rows. See a2v10-md-skill, metadata.md -> Owner.
 */
public class OwnerTests
{
    static async Task<NormalEndpointMetadata> LoadNormalAsync(String schema, String table) =>
        Assert.IsType<NormalEndpointMetadata>(
            await TestHost.GetService<DatabaseMetadataProvider>().GetEndpointAsync(null, schema, table));

    static async Task<String> Materialize(String endpoint, String action, MaterializeWhat what)
    {
        var mat = TestHost.GetService<EndpointMaterializer>();
        return (await mat.MaterializeAsync(endpoint, action, what)).Files[0].Text;
    }

    static TableColumn Column(TableMetadata table, String name) => table.AllColumns().Single(c => c.Name == name);

    static readonly IReadOnlyDictionary<String, OwnerDescriptor> NoRule = new Dictionary<String, OwnerDescriptor>();

    // Owner by target, Company by type - both from the record the reference sits in
    [Fact]
    public async Task A_contract_in_the_header_is_filtered_by_its_agent_and_company()
    {
        var documents = (await LoadNormalAsync("document", String.Empty)).Storage;

        var links = Column(documents, "Contract").OwnerLinks(documents, null, NoRule);

        Assert.Equal(["Agent:Agent", "Company:Company"], links.Select(l => $"{l.Owner.Name}:{l.Field.Name}").Order());
        Assert.All(links, l => Assert.False(l.Header));
    }

    // a row holds neither, so both come from the document
    [Fact]
    public async Task A_contract_in_a_row_takes_the_owners_of_the_header()
    {
        var documents = (await LoadNormalAsync("document", String.Empty)).Storage;
        var rows = documents.Details["Rows"];

        var links = Column(rows, "Contract").OwnerLinks(rows, documents, NoRule);

        Assert.Equal(2, links.Count);
        Assert.All(links, l => Assert.True(l.Header));
    }

    // no owner column on the target - no filter, and nothing is asked
    [Fact]
    public async Task A_reference_to_a_record_that_belongs_to_nobody_is_not_filtered()
    {
        var documents = (await LoadNormalAsync("document", String.Empty)).Storage;

        Assert.Empty(Column(documents, "Agent").OwnerLinks(documents, null, NoRule));
    }

    [Fact]
    public async Task Two_fields_that_could_hold_the_owner_are_refused()
    {
        var agent = await LoadNormalAsync("catalog", "agent");
        var contract = await LoadNormalAsync("catalog", "contract");
        var table = JsonConvert.DeserializeObject<TableMetadata>("""
            { "table": "T", "fields": { "Number": { "type": "autonum" },
                "Agent": { "type": "ref", "target": "/catalog/agent" },
                "Payer": { "type": "ref", "target": "/catalog/agent" },
                "Contract": { "type": "ref", "target": "/catalog/contract" } } }
            """, JsonSettings.CamelCaseSerializerSettings)!;
        table.SetDefaults(TableKind.Document, "document", "x");
        foreach (var c in table.Columns.Where(c => c.IsRef))
            c.RefTable = c.Name == "Contract" ? contract : agent;

        var ex = Assert.Throws<InvalidOperationException>(() => Column(table, "Contract").OwnerLinks(table, null, NoRule));
        Assert.Contains("[Agent], [Payer]", ex.Message);
        Assert.Contains("\"owner\": { \"Contract\": \"Agent\" }", ex.Message);
    }

    // the picker sends its owners to both roads: the browse url and the fetch
    [Fact]
    public async Task The_picker_sends_the_owners_of_its_record()
    {
        var view = await Materialize("/document/waybillin", "edit", MaterializeWhat.View);
        var template = await Materialize("/document/waybillin", "edit", MaterializeWhat.Template);

        Assert.Contains("""Data="{Bind Document.$ContractOwners}""", view);
        Assert.Contains("""Data="{Bind $ContractOwners}""", view);
        Assert.Contains("'TDocument.$ContractOwners'", template);
        Assert.Contains("Agent: this.Agent.$id, Company: this.Company.$id", template);
        Assert.Contains("Agent: this.$root.Document.Agent.$id", template);
    }

    // an id or nothing: an empty one filters nothing, and a column that is not an owner is never read
    [Fact]
    public async Task The_fetch_reads_owner_columns_only_and_skips_an_empty_one()
    {
        var contracts = (await LoadNormalAsync("catalog", "contract")).Storage;
        var prms = new ExpandoObject();
        var d = (IDictionary<String, Object?>)prms;
        d["Agent"] = 5L;
        d["Company"] = 0L;
        d["Name"] = "x";

        var owners = SqlBuilder.FetchOwners(contracts, new AppPlatformId(typeof(Int64)), prms);

        var (column, id) = Assert.Single(owners);
        Assert.Equal("Agent", column.Name);
        Assert.Equal(5L, id);
    }

    /* The browse of a catalog with folders: the owners of its url ride on the tree, which hands them
     * to the first lazy load of every node - the elements, not the tree, are what the owner narrows.
     */
    [Fact]
    public async Task The_browse_with_folders_sends_its_owners_to_the_lazy_load_of_the_elements()
    {
        var contracts = (await LoadNormalAsync("catalog", "contract")).Storage;
        var query = new ExpandoObject();
        ((IDictionary<String, Object?>)query)["Agent"] = "5";

        var owners = SqlBuilder.FetchOwners(contracts, new AppPlatformId(typeof(Int64)), query);
        var template = await Materialize("/catalog/item", "index", MaterializeWhat.Template);

        Assert.Equal("select [!$System!] = null, [!Folders.Agent!Filter] = @$Agent;", SqlBuilder.OwnerFiltersSql(owners));
        Assert.Contains("'Model.lazy.init': lazyInit", template);
        Assert.Contains("data.modelInfo = this.Folders.$ModelInfo;", template);
    }

    // the index opened from the menu has no owner to send, and its tree carries no filter
    [Fact]
    public void A_browse_with_no_owners_emits_no_filter() =>
        Assert.Equal(String.Empty, SqlBuilder.OwnerFiltersSql([]));

    // the header against its own fields, a row against the header's
    [Fact]
    public async Task The_save_holds_the_contract_against_its_owners()
    {
        var root = await LoadNormalAsync("document", String.Empty);
        var documents = root.Storage;

        var sql = SqlBuilder.OwnerCheck(documents, root.Declaration);

        Assert.Contains("from @Document s\n", sql.Replace("\r", ""));
        Assert.Contains("s.[Agent] is not null and not (r.[Agent] = s.[Agent] or r.[Agent] is null)", sql);
        Assert.Contains("cross join @Document h", sql);
        Assert.Contains("h.[Company] is not null and not (r.[Company] = h.[Company] or r.[Company] is null)", sql);
        Assert.Contains("N'UI:@[Error.Owner]'", sql);
    }

    /* A document is subordinate to nothing: its Company is the enterprise of its books, no owner. The
     * basis points at an order with a company, and nothing filters or checks it by that.
     */
    [Fact]
    public async Task A_reference_to_a_document_is_not_filtered_by_its_company()
    {
        var root = await LoadNormalAsync("document", String.Empty);
        var documents = root.Storage;
        var order = (await LoadNormalAsync("document", "order")).Storage;

        Assert.Contains(order.AllColumns(), c => c.Type == ColumnType.Company);
        Assert.Empty(order.OwnerColumns());
        Assert.Empty(Column(documents, "BaseOrder").OwnerLinks(documents, null, NoRule));
        Assert.DoesNotContain("[BaseOrder]", SqlBuilder.OwnerCheck(documents, root.Declaration));
    }

    [Fact]
    public void An_owner_outside_a_catalog_is_refused()
    {
        var table = JsonConvert.DeserializeObject<TableMetadata>("""
            { "table": "T", "fields": { "Number": { "type": "autonum" },
                "Agent": { "type": "owner", "target": "/catalog/agent" } } }
            """, JsonSettings.CamelCaseSerializerSettings)!;
        table.SetDefaults(TableKind.Document, "document", "x");

        var ex = Assert.Throws<InvalidOperationException>(() => DatabaseMetadataProvider.CheckOwnerColumn(table, "document", "x"));
        Assert.Contains("[Agent] is 'owner'", ex.Message);
    }

    // with no target the column is skipped by the linking, and the first read of its target fails nameless
    [Fact]
    public async Task An_owner_without_a_target_is_refused()
    {
        var contract = await LoadNormalAsync("catalog", "contract");
        var column = new TableColumn("Agent", ColumnType.Owner);

        var ex = Assert.Throws<InvalidOperationException>(() => DatabaseMetadataProvider.CheckUntargeted(contract, [column]));
        Assert.Contains("[Agent] is 'Owner' and declares no 'target'", ex.Message);
    }

    // a record whose owner is empty is everyone's: both roads of the picker offer it
    [Fact]
    public async Task A_record_with_no_owner_is_offered_to_every_owner()
    {
        var provider = TestHost.GetService<DatabaseMetadataProvider>();
        SqlBuilder Builder(String url, NormalEndpointMetadata endpoint, AppPlatformId platformId) => new(new BuilderDescriptor()
        {
            Endpoint = endpoint,
            PlatformUrl = new PlatformUrl(url),
            PlatformId = platformId,
            UseGrants = false,
        }, TestHost.Services);
        var contract = await provider.GetNormalEndpointAsync(null, "catalog", "contract");
        var platformId = await provider.GetPlatformIdAsync(null);
        var prms = new ExpandoObject();
        ((IDictionary<String, Object?>)prms)["Agent"] = 5L;

        var fetch = Builder("_page/catalog/contract/index/0", contract, platformId).FetchSqlText(prms);

        Assert.Contains("(a.[Agent] = @$Agent or a.[Agent] is null)", fetch);
    }

    /* The rule 'owner': where two fields could hold the owner, the scope names the one. TestApp:
     * document/debtmove moves a debt from a debtor to a creditor - two agents in the header, the
     * header's contract the debtor's, a debit row by the debtor and a credit row by the creditor.
     */
    static async Task<TableMetadata> TwoAgents()
    {
        var agent = await LoadNormalAsync("catalog", "agent");
        var contract = await LoadNormalAsync("catalog", "contract");
        var store = await LoadNormalAsync("catalog", "store");
        var table = JsonConvert.DeserializeObject<TableMetadata>("""
            { "table": "T", "fields": { "Number": { "type": "autonum" },
                "Agent": { "type": "ref", "target": "/catalog/agent" },
                "Payer": { "type": "ref", "target": "/catalog/agent" },
                "Store": { "type": "ref", "target": "/catalog/store" },
                "Contract": { "type": "ref", "target": "/catalog/contract" } } }
            """, JsonSettings.CamelCaseSerializerSettings)!;
        table.SetDefaults(TableKind.Document, "document", "x");
        foreach (var c in table.Columns.Where(c => c.IsRef))
            c.RefTable = c.Name switch { "Contract" => contract, "Store" => store, _ => agent };
        return table;
    }

    [Fact]
    public async Task The_rule_names_the_field_that_holds_the_owner()
    {
        var table = await TwoAgents();
        var declared = new Dictionary<String, OwnerDescriptor>() { ["Contract"] = new(Column(table, "Payer"), false) };

        var link = Assert.Single(Column(table, "Contract").OwnerLinks(table, null, declared));

        Assert.Equal("Agent:Payer", $"{link.Owner.Name}:{link.Field.Name}");
    }

    // a rule that says nothing true: no owner of the target is of the named field's target
    [Theory]
    [InlineData("Contract", "Store")]
    [InlineData("Agent", "Payer")]
    public async Task A_rule_naming_what_holds_no_owner_is_refused(String reference, String holder)
    {
        var table = await TwoAgents();
        var declared = new Dictionary<String, OwnerDescriptor>() { [reference] = new(Column(table, holder), false) };

        var ex = Assert.Throws<InvalidOperationException>(() => Column(table, reference).OwnerLinks(table, null, declared));
        Assert.Contains($"owner: '{reference}' -> '{holder}'", ex.Message);
    }

    [Theory]
    [InlineData("""{ "rules": { "owner": { "Contarct": "Agent" } } }""", "field 'Contarct' not found")]
    [InlineData("""{ "rules": { "owner": { "Sum": "Agent" } } }""", "'Sum' is not a reference")]
    [InlineData("""{ "rules": { "owner": { "Contract": "Payer" } } }""", "field 'Payer' not found")]
    [InlineData("""{ "rules": { "owner": { "Contract": "Contract" } } }""", "not its own owner")]
    [InlineData("""{ "rules": { "owner": { "Contract": "DueDate" } } }""", "'DueDate' is not a reference")]
    [InlineData("""{ "rules": { "when": [ { "test": "this.Sum > 0", "owner": { "Contract": "Agent" } } ] } }""", "declares 'owner'")]
    public async Task A_rule_that_cannot_hold_is_refused_at_load(String json, String message)
    {
        var storage = (await LoadNormalAsync("document", String.Empty)).Storage;
        var declaration = JsonConvert.DeserializeObject<DeclarationMetadata>(json, JsonSettings.CamelCaseSerializerSettings)!;

        var ex = Assert.Throws<InvalidOperationException>(() => declaration.Bake(storage));
        Assert.Contains(message, ex.Message);
    }

    // a contract in a row names the debtor of the document: the value is found in the header beyond the row
    [Fact]
    public async Task A_rule_of_a_row_names_a_field_of_the_header()
    {
        var storage = (await LoadNormalAsync("document", String.Empty)).Storage;
        var declaration = JsonConvert.DeserializeObject<DeclarationMetadata>("""
            { "details": { "Rows": { "rules": { "owner": { "Contract": "Agent" } } } } }
            """, JsonSettings.CamelCaseSerializerSettings)!;

        var rowSet = declaration.Bake(storage).Details["Rows"].RowSets[0];

        var owner = rowSet.Owners["Contract"];
        Assert.Equal("Agent", owner.Field.Name);
        Assert.True(owner.Header);
    }

    // layered by key, as inherit: a document over the storage names another field for the same reference
    [Fact]
    public void The_rule_layers_by_key()
    {
        var storage = new RuleMetadata() { Owner = new() { ["Contract"] = "Agent", ["Account"] = "Agent" } };
        var own = new RuleMetadata() { Owner = new() { ["Contract"] = "Payer" } };

        var merged = RuleMetadata.Merge(own, storage).Owner;

        Assert.Equal("Payer", merged["Contract"]);
        Assert.Equal("Agent", merged["Account"]);
    }

    [Fact]
    public async Task An_operation_declaring_owner_is_refused()
    {
        var storage = (await LoadNormalAsync("document", String.Empty)).Storage;
        var operation = JsonConvert.DeserializeObject<OperationFileMetadata>("""
            { "post": [ { "journal": "/journal/stock", "dir": "in" } ],
              "rules": { "owner": { "Contract": "Agent" } } }
            """, JsonSettings.CamelCaseSerializerSettings)!;
        var declaration = new DeclarationMetadata()
        {
            Storage = "/document",
            Operations = ["x"],
            OperationDeclarations = [DatabaseMetadataProvider.ToOperationDeclaration("x.operation.json", "receipt", "x", operation)]
        };

        var ex = Assert.Throws<InvalidOperationException>(() => declaration.Bake(storage));
        Assert.Contains("declares 'owner'", ex.Message);
    }

    // the save: the header's contract by the debtor; each kind of row by the field its own rule names
    [Fact]
    public async Task The_save_holds_each_row_set_against_the_field_its_rule_names()
    {
        var move = await LoadNormalAsync("document", "debtmove");

        var blocks = SqlBuilder.OwnerCheck(move.Storage, move.Declaration)
            .Split("if exists", StringSplitOptions.RemoveEmptyEntries);
        String Block(String source) => Assert.Single(blocks, b => b.Contains($"from {source} s"));

        Assert.Contains("s.[Debtor] is not null and not (r.[Agent] = s.[Debtor]", Block("@Move"));
        Assert.Contains("h.[Debtor] is not null and not (r.[Agent] = h.[Debtor]", Block("@DebitRows"));
        Assert.DoesNotContain("Creditor", Block("@DebitRows"));
        Assert.Contains("h.[Creditor] is not null and not (r.[Agent] = h.[Creditor]", Block("@CreditRows"));
        Assert.Contains("h.[Company]", Block("@CreditRows"));
    }

    // the picker: a property of each type, a kind with its own rule
    [Fact]
    public async Task The_picker_of_each_kind_sends_the_field_its_rule_names()
    {
        var template = await Materialize("/document/debtmove", "edit", MaterializeWhat.Template);
        var view = await Materialize("/document/debtmove", "edit", MaterializeWhat.View);

        Assert.Contains("'TMove.$ContractOwners'", template);
        Assert.Contains("Agent: this.Debtor.$id, Company: this.Company.$id", template);
        Assert.Contains("'TDebitRow.$ContractOwners'(this: TDebitRow) { return { Agent: this.$root.Move.Debtor.$id", template);
        Assert.Contains("'TCreditRow.$ContractOwners'(this: TCreditRow) { return { Agent: this.$root.Move.Creditor.$id", template);
        Assert.Contains("""Data="{Bind Move.$ContractOwners}""", view);
        Assert.Contains("""Data="{Bind $ContractOwners}""", view);
    }
}
