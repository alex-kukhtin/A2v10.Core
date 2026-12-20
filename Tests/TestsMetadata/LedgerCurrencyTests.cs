// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using A2v10.Metadata;
using A2v10.Services;

namespace A2v10.Metadata.Tests;

/* A ledger's currency: the key 'currency' brings Currency and CurSum into the baseline, IsCurrency on
 * an account asks for them. TestApp: ledger/national is kept in /catalog/currency, 312 and 632 are
 * IsCurrency, waybillimport credits 632 in the document's currency. See a2v10-md-skill, ledger.md.
 */
public class LedgerCurrencyTests
{
    const String Seed = "accplan/national/seed.json";

    static async Task<NormalEndpointMetadata> LoadNormalAsync(String schema, String table) =>
        Assert.IsType<NormalEndpointMetadata>(
            await TestHost.GetService<DatabaseMetadataProvider>().GetEndpointAsync(null, schema, table));

    static async Task<TableMetadata> ChartAsync() => (await LoadNormalAsync("accplan", "national")).Storage;

    static Dictionary<String, JToken> Row(String json) =>
        JsonConvert.DeserializeObject<Dictionary<String, JToken>>(json)!;

    // a ledger over TestApp's chart, built from text: 361 is split by Agent, so it has one
    static async Task<TableMetadata> LedgerAsync(String keys)
    {
        var ledger = JsonConvert.DeserializeObject<TableMetadata>($$"""
            { "table": "Budget", "accplan": "/accplan/national", {{keys}}
              "fields": { "Document": { "type": "Document", "target": "/document" }, "Agent": { "type": "Ref", "target": "/catalog/agent" } } }
            """, JsonSettings.CamelCaseSerializerSettings)!;
        ledger.SetDefaults(TableKind.Ledger, "ledger", "budget");
        ledger.AllColumns().First(c => c.Name == Constants.FieldNames.Acc).RefTable = await LoadNormalAsync("accplan", "national");
        return ledger;
    }

    [Fact]
    public async Task The_key_brings_the_currency_and_the_sum_in_it_into_the_baseline()
    {
        var ledger = (await LoadNormalAsync("ledger", "national")).Storage;

        var currency = ledger.AllColumns().Single(c => c.Name == Constants.FieldNames.Currency);
        Assert.Equal(ColumnType.Ref, currency.Type);
        Assert.Equal("/catalog/currency", currency.Target);
        Assert.Equal(ColumnType.Amount, ledger.AllColumns().Single(c => c.Name == Constants.FieldNames.CurSum).Type);
    }

    [Fact]
    public async Task Without_the_key_there_are_no_currency_columns()
    {
        var ledger = await LedgerAsync("");

        Assert.DoesNotContain(ledger.AllColumns(), c => c.Name is Constants.FieldNames.Currency or Constants.FieldNames.CurSum);
    }

    [Fact]
    public void The_key_is_refused_anywhere_but_on_a_ledger()
    {
        var catalog = JsonConvert.DeserializeObject<TableMetadata>(
            """{ "table": "Agents", "currency": "/catalog/currency" }""", JsonSettings.CamelCaseSerializerSettings)!;
        catalog.SetDefaults(TableKind.Catalog, "catalog", "agent");

        var ex = Assert.Throws<InvalidOperationException>(() => DatabaseMetadataProvider.CheckLedgerKeys(catalog, "catalog", "agent"));
        Assert.Contains("'currency'", ex.Message);
    }

    [Fact]
    public async Task An_account_kept_in_currencies_is_a_json_boolean()
    {
        var chart = await ChartAsync();

        Assert.True(AccountRows.Row(Seed, chart, "312", Row("""
            { "Name": "x", "AccountType": "Asset", "NormalBalance": "Debit", "IsCurrency": true }
            """)).IsCurrency);
        Assert.False(AccountRows.Row(Seed, chart, "311", Row("""
            { "Name": "x", "AccountType": "Asset", "NormalBalance": "Debit" }
            """)).IsCurrency);
        // a bit literal reads any other text as 0 - 'yes' would silently be 'no'
        Assert.Throws<InvalidOperationException>(() => AccountRows.Row(Seed, chart, "312", Row("""
            { "Name": "x", "AccountType": "Asset", "NormalBalance": "Debit", "IsCurrency": 1 }
            """)));
    }

    // TestApp's chart has IsCurrency accounts and its ledger the key; loading it at all is the check passing
    [Fact]
    public async Task A_chart_with_a_currency_account_asks_every_ledger_for_the_key()
    {
        DatabaseMetadataProvider.CheckLedgerColumns((await LoadNormalAsync("ledger", "national")).Storage);

        var budget = await LedgerAsync("");
        var ex = Assert.Throws<InvalidOperationException>(() => DatabaseMetadataProvider.CheckLedgerColumns(budget));
        Assert.Contains("'312'", ex.Message);
        Assert.Contains("'currency'", ex.Message);
    }

    [Fact]
    public async Task The_currencies_are_a_catalog()
    {
        var ledger = await LedgerAsync(""" "currency": "/enum/vatrate", """);
        ledger.AllColumns().First(c => c.Name == Constants.FieldNames.Currency).RefTable = await LoadNormalAsync("enum", "vatrate");

        var ex = Assert.Throws<InvalidOperationException>(() => DatabaseMetadataProvider.CheckLedgerColumns(ledger));
        Assert.Contains("not a catalog", ex.Message);
    }

    [Fact]
    public async Task A_leg_onto_a_currency_account_names_the_currency_and_the_sum()
    {
        var account = (await ChartAsync()).Rows.Single(r => r.Id == "632");

        DatabaseMetadataProvider.CheckAccountLeg("p", "ct",
            new() { Const = new() { ["Acc"] = "632" }, Document = new() { ["Currency"] = "Currency" }, Row = new() { ["CurSum"] = "Sum" } }, account);
        var ex = Assert.Throws<InvalidOperationException>(() => DatabaseMetadataProvider.CheckAccountLeg("p", "ct",
            new() { Const = new() { ["Acc"] = "632" }, Document = new() { ["Agent"] = "Agent" } }, account));
        Assert.Contains("[Currency], [CurSum]", ex.Message);
    }

    /* waybillimport: Dt 281 per row, Kt 632 collapsed. CurSum goes where Sum goes - read from the row,
     * summed in the collapse and out of the key; Currency is in the key, as any header value.
     */
    [Fact]
    public async Task The_sum_in_currency_is_summed_when_the_leg_collapses()
    {
        var post = new PostStatements(await LoadNormalAsync("document", "waybillimport")).Post;

        Assert.Contains("[Dt$Currency] = null, [Ct$Currency] = d.[Currency]", post);
        Assert.Contains("[Dt$CurSum] = 0, [Ct$CurSum] = r.[Sum]", post);
        var credit = post.Split('\n').Single(l => l.StartsWith("select") && l.Contains(", -1, "));
        Assert.Contains(", null, -1, ", credit);
        Assert.Contains("[Ct$Currency], sum([Ct$CurSum])", credit);
        // summed, not a key: the keys run from 'group by' to 'having'
        Assert.DoesNotContain("[Ct$CurSum]", credit[credit.IndexOf("group by")..credit.IndexOf(" having ")]);
    }

    [Fact]
    public async Task Storno_negates_the_sum_in_currency()
    {
        var post = new PostStatements(await LoadNormalAsync("document", "importreturn")).Post;

        Assert.Contains("[Ct$CurSum] = -r.[Sum]", post);
    }

    static async Task<InvalidOperationException> RefusedAsync(PostLegMetadata ct)
    {
        var import = await LoadNormalAsync("document", "waybillimport");
        var p = import.Declaration.Post!.Single();
        var changed = import with { Declaration = import.Declaration with { Post = [p with { Ct = ct }] } };
        return Assert.Throws<InvalidOperationException>(() => new PostStatements(changed).Post);
    }

    // under 'each' the header's sum would be repeated per row and summed N times
    [Fact]
    public async Task The_sum_in_currency_is_read_from_where_the_sum_is()
    {
        var ex = await RefusedAsync(new() { Const = new() { ["Acc"] = "632" }, Document = new() { ["Currency"] = "Currency", ["CurSum"] = "Sum" } });
        Assert.Contains("'row'", ex.Message);
    }

    [Fact]
    public async Task A_sum_in_currency_without_the_currency_is_refused()
    {
        var ex = await RefusedAsync(new() { Const = new() { ["Acc"] = "632" }, Row = new() { ["CurSum"] = "Sum" } });
        Assert.Contains("no [Currency]", ex.Message);
    }
}
