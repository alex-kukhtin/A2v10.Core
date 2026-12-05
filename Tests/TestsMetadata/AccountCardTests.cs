// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System.Dynamic;

using A2v10.Metadata;
using A2v10.Services;

namespace A2v10.Metadata.Tests;

/* The card of an account: a row per document and side, the balance after it; the total a schema's.
 * TestApp: agentcard over ledger/national, currencycard the same with Currency among its filters.
 */
public class AccountCardTests
{
    static DatabaseMetadataProvider Metadata => TestHost.GetService<DatabaseMetadataProvider>();

    static async Task<ReportEndpointMetadata> EndpointAsync(String name) =>
        Assert.IsType<ReportEndpointMetadata>(await Metadata.GetEndpointAsync(null, "report", name));

    static async Task<AccountCardReportBuilder> BuilderAsync(String name)
    {
        var builder = Assert.IsType<AccountCardReportBuilder>(BaseReportBuilder.Create(TestHost.Services,
            await EndpointAsync(name), new AppPlatformId(typeof(Int64)), useGrants: false));
        builder.SetGrouping(new ExpandoObject());
        return builder;
    }

    [Fact]
    public async Task The_account_is_the_type_s_own_required_filter()
    {
        var report = (await EndpointAsync("agentcard")).Report;

        Assert.Equal(new[] { "Acc", "Agent", "Company" }, report.Filters);
        Assert.Equal(new[] { "Acc", "Company" }, report.Required);
    }

    // a document's legs on one side are one row; both sides - two
    [Fact]
    public async Task A_row_is_a_document_and_a_side()
    {
        var sql = (await BuilderAsync("agentcard")).CreateSqlText();

        Assert.Contains("group by j.[Document], j.[Moniker], j.[Operation], j.[Date], j.[InOut]", sql);
        Assert.Contains("[Sum] = sum(j.[Sum])", sql);
    }

    // a payment ahead of the receipt on a liability would show an advance the day never had
    [Fact]
    public async Task Within_a_day_the_side_of_the_balance_goes_first()
    {
        var sql = (await BuilderAsync("agentcard")).CreateSqlText();

        Assert.Contains("[Dir] = case when a.[NormalBalance] = N'Credit' then iif(D.[InOut] = -1, 0, 1) else iif(D.[InOut] = 1, 0, 1) end", sql);
        Assert.Contains("[Balance] = T.[Start] + sum(C.[Sum] * C.[InOut]) over (order by C.[Date], C.[Dir], C.[Document], C.[Moniker] rows unbounded preceding)", sql);
    }

    // one number per row, on the side the account keeps it; the total per grain, as a schema's
    [Fact]
    public async Task A_row_s_balance_is_collapsed_and_the_total_s_is_laid_out_per_grain()
    {
        var sql = (await BuilderAsync("agentcard")).CreateSqlText();

        Assert.Contains("group by j.[Acc], k.[Agent]", sql);
        Assert.Contains("[Start] = isnull(sum(R.[Start]), 0)", sql);
        Assert.Contains("then B.[Balance]", sql);
    }

    [Fact]
    public async Task A_row_names_its_document_and_operation()
    {
        var builder = await BuilderAsync("agentcard");

        Assert.Equal(new[] { "Document", "Moniker", "Operation" }, builder.RowGroups);
        Assert.Equal(1, builder.RowDepth);
        Assert.Equal(new[] { "Date" }, builder.RowDetails);
        Assert.Equal(new[] { "DtSum", "CtSum", "DtBalance", "CtBalance" }, builder.RowNumbers);
        Assert.Equal(new[] { "DtStart", "CtStart", "DtSum", "CtSum", "DtEnd", "CtEnd" }, builder.SummaryNumbers);
        Assert.Equal(new[] { "Sum" }, builder.Measures);
    }

    // a sum across currencies means nothing: the numbers in one are there only with one picked
    [Fact]
    public async Task With_a_currency_offered_the_same_numbers_come_in_it()
    {
        var builder = await BuilderAsync("currencycard");
        var sql = builder.CreateSqlText();

        Assert.Equal(new[] { "DtSum", "CtSum", "DtBalance", "CtBalance", "CurDtSum", "CurCtSum", "CurDtBalance", "CurCtBalance" }, builder.RowNumbers);
        Assert.Equal(new[] { "Sum", "CurSum" }, builder.Measures);
        Assert.Contains("[CurSum] = sum(j.[CurSum])", sql);
        Assert.Contains("[CurDtBalance] = iif(@$Currency is null, null, X.[CurDtBalance])", sql);
        Assert.Contains("(@$Currency is null or j.[Currency] = @$Currency)", sql);
    }

    [Fact]
    public async Task Without_currency_in_the_filters_there_are_no_numbers_in_it()
    {
        var sql = (await BuilderAsync("agentcard")).CreateSqlText();

        Assert.DoesNotContain("CurSum", sql);
    }

    [Theory]
    [InlineData("agentcard")]
    [InlineData("currencycard")]
    public async Task A_card_passes_every_stage(String name)
    {
        var result = await new EndpointValidator(Metadata,
            TestHost.GetService<A2v10.Infrastructure.IAppCodeProvider>(),
            TestHost.Services,
            TestHost.GetService<A2v10.Infrastructure.ILocalizer>()).ValidateAsync($"/report/{name}");

        Assert.Null(result.Error);
    }

    // a trial balance's row is an account: the card takes it
    [Fact]
    public async Task A_trial_balance_opens_a_card()
    {
        var source = new ReportEndpointMetadata()
        {
            Schema = "report", Name = "x", Surface = (await EndpointAsync("agentcard")).Surface,
            Report = new ReportMetadata() { Type = ReportType.TrialBalance, Filters = ["Company"], Required = ["Company"], Entries = ["/report/agentcard"] }
        };

        DatabaseMetadataProvider.CheckBreakdown(source, "entries", "/report/agentcard", await EndpointAsync("agentcard"), ReportMetadata.Breakdowns);
    }

    // a schema's row is a corresponding account, and a card has no filter for one
    [Fact]
    public async Task A_schema_does_not_open_a_card()
    {
        var source = new ReportEndpointMetadata()
        {
            Schema = "report", Name = "x", Surface = (await EndpointAsync("agentcard")).Surface,
            Report = new ReportMetadata() { Type = ReportType.AccountSchema, Filters = ["Company"], Required = ["Company"], Entries = ["/report/agentcard"] }
        };

        var ex = Assert.Throws<InvalidOperationException>(() =>
            DatabaseMetadataProvider.CheckBreakdown(source, "entries", "/report/agentcard", Metadata.GetEndpointAsync(null, "report", "agentcard").Result,
                ReportMetadata.Breakdowns));
        Assert.Contains("has no filter 'CorrAcc'", ex.Message);
    }
}
